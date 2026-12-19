#!/usr/bin/env bun
// Zero-dependency OPC-compliant .vsix packager and verifier for tooling/vscode-wowui.
// Runs directly on Bun 1.4.5+ (or Node.js) with zero external npm dependencies.
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

const EXTENSION_DIR = path.resolve(__dirname, '..');
const STRICT_SEMVER_RE = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;
const MAX_INT32 = 2147483647;
// Shared UTC 2020-01-01T00:00:00Z epoch with tooling/vs-wowui (valid through year 2088 within Int32).
const AUTO_VERSION_EPOCH_SECONDS = 1577836800;
const PNG_SIGNATURE = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
const VALID_TARGET_PLATFORMS = new Set([
  'win32-x64',
  'win32-arm64',
  'linux-x64',
  'linux-arm64',
  'linux-armhf',
  'alpine-x64',
  'alpine-arm64',
  'darwin-x64',
  'darwin-arm64',
  'web',
  'universal'
]);
let lastAutoPatch = 0;

function normalizeTargetPlatform(target) {
  if (target === undefined || target === null || String(target).trim().length === 0) {
    return null;
  }
  const normalized = String(target).trim().toLowerCase();
  if (!VALID_TARGET_PLATFORMS.has(normalized)) {
    throw new Error(
      `Invalid --target platform '${target}'. Allowed values: ${Array.from(VALID_TARGET_PLATFORMS).join(', ')}.`
    );
  }
  return normalized;
}

function parseStrictThreePartSemver(versionText, label) {
  const text = String(versionText ?? '').trim();
  const match = STRICT_SEMVER_RE.exec(text);
  if (!match) {
    throw new Error(`Invalid ${label} '${versionText}'. VS Code extensions require a strict 3-part numeric SemVer (Major.Minor.Patch, e.g. 0.3.1).`);
  }
  const major = Number(match[1]);
  const minor = Number(match[2]);
  const patch = Number(match[3]);
  if (major > MAX_INT32 || minor > MAX_INT32 || patch > MAX_INT32) {
    throw new Error(`Invalid ${label} '${versionText}'. Each numeric version segment must be <= ${MAX_INT32}.`);
  }
  return { major, minor, patch, text };
}

function resolvePackageVersion(baseVersion, options = {}) {
  const base = parseStrictThreePartSemver(baseVersion, 'package.json version');

  if (options.version !== undefined && options.version !== null && String(options.version).trim().length > 0) {
    return parseStrictThreePartSemver(options.version, '--version').text;
  }

  if (options.autoVersion === false) {
    return base.text;
  }

  const elapsedSeconds = Math.floor(Date.now() / 1000) - AUTO_VERSION_EPOCH_SECONDS;
  const nextPatch = Math.max(base.patch + 1, elapsedSeconds, lastAutoPatch + 1);
  if (nextPatch > MAX_INT32) {
    throw new Error(`Computed auto-increment patch version '${nextPatch}' exceeds Int32.MaxValue (${MAX_INT32}).`);
  }
  lastAutoPatch = nextPatch;
  return `${base.major}.${base.minor}.${nextPatch}`;
}

// Precomputed IEEE 802.3 CRC-32 lookup table
const CRC_TABLE = new Uint32Array(256);
for (let i = 0; i < 256; i++) {
  let c = i;
  for (let k = 0; k < 8; k++) {
    c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
  }
  CRC_TABLE[i] = c >>> 0;
}

function crc32(buf) {
  let c = 0xffffffff;
  for (let i = 0; i < buf.length; i++) {
    c = CRC_TABLE[(c ^ buf[i]) & 0xff] ^ (c >>> 8);
  }
  return (c ^ 0xffffffff) >>> 0;
}

function toDosTimeDate(date) {
  const year = Math.max(1980, date.getUTCFullYear());
  const dosTime =
    ((date.getUTCHours() & 0x1f) << 11) |
    ((date.getUTCMinutes() & 0x3f) << 5) |
    ((Math.floor(date.getUTCSeconds() / 2)) & 0x1f);
  const dosDate =
    (((year - 1980) & 0x7f) << 9) |
    (((date.getUTCMonth() + 1) & 0x0f) << 5) |
    (date.getUTCDate() & 0x1f);
  return { dosTime, dosDate };
}

function createZipArchive(entries) {
  // Deterministic timestamp for reproducible .vsix archives
  const { dosTime, dosDate } = toDosTimeDate(new Date('2026-12-16T00:00:00Z'));
  const localParts = [];
  const centralParts = [];
  let offset = 0;

  for (const entry of entries) {
    const nameBytes = Buffer.from(entry.zipPath.replace(/\\/g, '/'), 'utf8');
    const rawData = Buffer.isBuffer(entry.data) ? entry.data : Buffer.from(entry.data, 'utf8');
    const compressed = zlib.deflateRawSync(rawData, { level: 9 });
    const useDeflate = compressed.length < rawData.length;
    const payload = useDeflate ? compressed : rawData;
    const method = useDeflate ? 8 : 0;
    const crc = crc32(rawData);

    // Local File Header (30 bytes + filename)
    const localHeader = Buffer.alloc(30);
    localHeader.writeUInt32LE(0x04034b50, 0);
    localHeader.writeUInt16LE(20, 4); // version needed: 2.0
    localHeader.writeUInt16LE(0x0800, 6); // UTF-8 filename flag
    localHeader.writeUInt16LE(method, 8);
    localHeader.writeUInt16LE(dosTime, 10);
    localHeader.writeUInt16LE(dosDate, 12);
    localHeader.writeUInt32LE(crc, 14);
    localHeader.writeUInt32LE(payload.length, 18);
    localHeader.writeUInt32LE(rawData.length, 22);
    localHeader.writeUInt16LE(nameBytes.length, 26);
    localHeader.writeUInt16LE(0, 28);

    localParts.push(localHeader, nameBytes, payload);

    // Central Directory Header (46 bytes + filename)
    const centralHeader = Buffer.alloc(46);
    centralHeader.writeUInt32LE(0x02014b50, 0);
    centralHeader.writeUInt16LE(entry.executable ? ((3 << 8) | 20) : 20, 4); // version made by (Unix 2.0 when executable)
    centralHeader.writeUInt16LE(20, 6); // version needed
    centralHeader.writeUInt16LE(0x0800, 8); // UTF-8 flag
    centralHeader.writeUInt16LE(method, 10);
    centralHeader.writeUInt16LE(dosTime, 12);
    centralHeader.writeUInt16LE(dosDate, 14);
    centralHeader.writeUInt32LE(crc, 16);
    centralHeader.writeUInt32LE(payload.length, 20);
    centralHeader.writeUInt32LE(rawData.length, 24);
    centralHeader.writeUInt16LE(nameBytes.length, 28);
    centralHeader.writeUInt16LE(0, 30); // extra length
    centralHeader.writeUInt16LE(0, 32); // comment length
    centralHeader.writeUInt16LE(0, 34); // disk number start
    centralHeader.writeUInt16LE(0, 36); // internal attrs
    centralHeader.writeUInt32LE(entry.executable ? ((0o100755 << 16) >>> 0) : 0, 38); // external attrs
    centralHeader.writeUInt32LE(offset, 42);

    centralParts.push(centralHeader, nameBytes);
    offset += localHeader.length + nameBytes.length + payload.length;
  }

  const centralDir = Buffer.concat(centralParts);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4);
  eocd.writeUInt16LE(0, 6);
  eocd.writeUInt16LE(entries.length, 8);
  eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(centralDir.length, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, centralDir, eocd]);
}

function xmlEscape(value) {
  return String(value ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

const BASE_CONTENT_TYPES = new Map([
  ['json', 'application/json'],
  ['code-snippets', 'application/json'],
  ['js', 'application/javascript'],
  ['md', 'text/markdown'],
  ['png', 'image/png'],
  ['vsixmanifest', 'text/xml']
]);

function inferExtraContentType(ext) {
  switch (ext) {
    case 'xml':
    case 'config':
      return 'text/xml';
    case 'txt':
      return 'text/plain';
    case 'svg':
      return 'image/svg+xml';
    default:
      return 'application/octet-stream';
  }
}

function buildContentTypesXml(extraZipPaths) {
  const pathList = Array.isArray(extraZipPaths)
    ? extraZipPaths
    : (extraZipPaths ? [extraZipPaths] : []);

  const extraDefaults = new Map();
  const overrides = new Map([
    ['/extension/LICENSE', 'text/plain']
  ]);

  for (const rawPath of pathList) {
    if (!rawPath) continue;
    const norm = String(rawPath).replace(/\\/g, '/').replace(/^\/+/, '');
    const ext = path.extname(norm).replace(/^\./, '').toLowerCase();
    if (ext.length > 0) {
      if (!BASE_CONTENT_TYPES.has(ext) && !extraDefaults.has(ext)) {
        extraDefaults.set(ext, inferExtraContentType(ext));
      }
    } else {
      overrides.set(`/${norm}`, 'application/octet-stream');
    }
  }

  const lines = [];
  for (const [ext, contentType] of BASE_CONTENT_TYPES.entries()) {
    lines.push(`  <Default Extension="${xmlEscape(ext)}" ContentType="${xmlEscape(contentType)}"/>`);
  }
  for (const ext of Array.from(extraDefaults.keys()).sort()) {
    lines.push(`  <Default Extension="${xmlEscape(ext)}" ContentType="${xmlEscape(extraDefaults.get(ext))}"/>`);
  }
  for (const partName of Array.from(overrides.keys()).sort()) {
    lines.push(`  <Override PartName="${xmlEscape(partName)}" ContentType="${xmlEscape(overrides.get(partName))}"/>`);
  }

  return `<?xml version="1.0" encoding="utf-8"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
${lines.join('\n')}
</Types>
`;
}

function buildVsixManifest(pkg, options = {}) {
  const categories = (pkg.categories || []).join(',');
  const tags = (pkg.keywords || []).join(',');
  const targetPlatform = normalizeTargetPlatform(options.targetPlatform);
  const targetPlatformAttr = targetPlatform ? ` TargetPlatform="${xmlEscape(targetPlatform)}"` : '';

  const repoUrl = typeof pkg.repository === 'string' ? pkg.repository : (pkg.repository?.url || '');
  const bugsUrl = typeof pkg.bugs === 'string' ? pkg.bugs : (pkg.bugs?.url || '');
  const homepageUrl = pkg.homepage || '';

  const properties = [
    `<Property Id="Microsoft.VisualStudio.Code.Engine" Value="${xmlEscape(pkg.engines?.vscode || '^1.95.0')}" />`,
    '<Property Id="Microsoft.VisualStudio.Code.ExtensionDependencies" Value="" />',
    '<Property Id="Microsoft.VisualStudio.Code.ExtensionPack" Value="" />',
    '<Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="workspace" />'
  ];

  if (pkg.galleryBanner?.color) {
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Branding.Color" Value="${xmlEscape(pkg.galleryBanner.color)}" />`);
  }
  if (pkg.galleryBanner?.theme) {
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Branding.Theme" Value="${xmlEscape(pkg.galleryBanner.theme)}" />`);
  }
  if (repoUrl) {
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Links.Source" Value="${xmlEscape(repoUrl)}" />`);
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Links.GitHub" Value="${xmlEscape(repoUrl)}" />`);
  }
  if (homepageUrl) {
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Links.Getstarted" Value="${xmlEscape(homepageUrl)}" />`);
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Links.Learn" Value="${xmlEscape(homepageUrl)}" />`);
  }
  if (bugsUrl) {
    properties.push(`<Property Id="Microsoft.VisualStudio.Services.Links.Support" Value="${xmlEscape(bugsUrl)}" />`);
  }
  if (pkg.qna === 'marketplace') {
    properties.push('<Property Id="Microsoft.VisualStudio.Services.EnableMarketplaceQnA" Value="true" />');
  }
  properties.push('<Property Id="Microsoft.VisualStudio.Services.GitHubFlavoredMarkdown" Value="true" />');

  const tagsLine = tags.length > 0 ? `\n    <Tags>${xmlEscape(tags)}</Tags>` : '';

  return `<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
  <Metadata>
    <Identity Language="en-US" Id="${xmlEscape(pkg.name)}" Version="${xmlEscape(pkg.version)}" Publisher="${xmlEscape(pkg.publisher)}"${targetPlatformAttr} />
    <DisplayName>${xmlEscape(pkg.displayName || pkg.name)}</DisplayName>
    <Description xml:space="preserve">${xmlEscape(pkg.description || '')}</Description>${tagsLine}
    <Categories>${xmlEscape(categories)}</Categories>
    <GalleryFlags>Public</GalleryFlags>
    <Properties>
      ${properties.join('\n      ')}
    </Properties>
    <License>extension/LICENSE</License>
    <Icon>extension/icon.png</Icon>
  </Metadata>
  <Installation>
    <InstallationTarget Id="Microsoft.VisualStudio.Code" />
  </Installation>
  <Dependencies />
  <Assets>
    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true" />
    <Asset Type="Microsoft.VisualStudio.Services.Content.Details" Path="extension/README.md" Addressable="true" />
    <Asset Type="Microsoft.VisualStudio.Services.Content.Changelog" Path="extension/CHANGELOG.md" Addressable="true" />
    <Asset Type="Microsoft.VisualStudio.Services.Content.License" Path="extension/LICENSE" Addressable="true" />
    <Asset Type="Microsoft.VisualStudio.Services.Icons.Default" Path="extension/icon.png" Addressable="true" />
  </Assets>
</PackageManifest>
`;
}

function collectDirectoryFiles(rootDir, baseDir = rootDir, acc = []) {
  const dirEntries = fs.readdirSync(baseDir, { withFileTypes: true })
    .sort((a, b) => a.name.localeCompare(b.name));
  for (const dirent of dirEntries) {
    const fullPath = path.join(baseDir, dirent.name);
    if (dirent.isDirectory()) {
      collectDirectoryFiles(rootDir, fullPath, acc);
    } else if (dirent.isFile()) {
      const relPath = path.relative(rootDir, fullPath).replace(/\\/g, '/');
      acc.push({ fullPath, relPath });
    }
  }
  return acc;
}

function shouldMarkExecutable(fullPath, zipPath) {
  const baseName = path.basename(zipPath).toLowerCase();
  const ext = path.extname(baseName);
  if (ext === '' && (baseName === 'wowui-lsp' || baseName === 'wowui-preview-host')) {
    return true;
  }
  try {
    const stat = fs.statSync(fullPath);
    if (process.platform !== 'win32' && (stat.mode & 0o111) !== 0) {
      return true;
    }
  } catch {
    // Ignore stat errors; caller validates existence separately.
  }
  return false;
}

function readZipArchive(vsixBuffer) {
  // Locate End of Central Directory (EOCD)
  let eocdPos = -1;
  for (let i = vsixBuffer.length - 22; i >= Math.max(0, vsixBuffer.length - 65557); i--) {
    if (vsixBuffer.readUInt32LE(i) === 0x06054b50) {
      eocdPos = i;
      break;
    }
  }
  if (eocdPos < 0) throw new Error('Invalid VSIX: EOCD signature not found.');

  const totalEntries = vsixBuffer.readUInt16LE(eocdPos + 10);
  const cdOffset = vsixBuffer.readUInt32LE(eocdPos + 16);
  const files = new Map();

  let pos = cdOffset;
  for (let i = 0; i < totalEntries; i++) {
    if (vsixBuffer.readUInt32LE(pos) !== 0x02014b50) {
      throw new Error(`Invalid VSIX: malformed central directory entry at ${pos}.`);
    }
    const method = vsixBuffer.readUInt16LE(pos + 10);
    const expectedCrc = vsixBuffer.readUInt32LE(pos + 16);
    const compSize = vsixBuffer.readUInt32LE(pos + 20);
    const uncompSize = vsixBuffer.readUInt32LE(pos + 24);
    const nameLen = vsixBuffer.readUInt16LE(pos + 28);
    const extraLen = vsixBuffer.readUInt16LE(pos + 30);
    const commentLen = vsixBuffer.readUInt16LE(pos + 32);
    const localOffset = vsixBuffer.readUInt32LE(pos + 42);
    const name = vsixBuffer.subarray(pos + 46, pos + 46 + nameLen).toString('utf8');
    pos += 46 + nameLen + extraLen + commentLen;

    if (vsixBuffer.readUInt32LE(localOffset) !== 0x04034b50) {
      throw new Error(`Invalid VSIX: malformed local file header for '${name}'.`);
    }
    const localNameLen = vsixBuffer.readUInt16LE(localOffset + 26);
    const localExtraLen = vsixBuffer.readUInt16LE(localOffset + 28);
    const dataStart = localOffset + 30 + localNameLen + localExtraLen;
    const rawSlice = vsixBuffer.subarray(dataStart, dataStart + compSize);
    const inflated = method === 8 ? zlib.inflateRawSync(rawSlice) : Buffer.from(rawSlice);

    if (inflated.length !== uncompSize) {
      throw new Error(`Invalid VSIX: uncompressed length mismatch for '${name}'.`);
    }
    if (crc32(inflated) !== expectedCrc) {
      throw new Error(`Invalid VSIX: CRC-32 mismatch for '${name}'.`);
    }

    files.set(name, inflated);
  }

  return files;
}

function packageVsix(options = {}) {
  const pkgPath = path.join(EXTENSION_DIR, 'package.json');
  const pkg = JSON.parse(fs.readFileSync(pkgPath, 'utf8'));
  const effectiveVersion = resolvePackageVersion(pkg.version, options);
  const targetPlatform = normalizeTargetPlatform(options.targetPlatform);
  const packagedPkg = { ...pkg, version: effectiveVersion };

  // Enforce canonical grammar and language-configuration byte-identity before packaging
  const canonicalGrammar = path.resolve(EXTENSION_DIR, '..', 'grammars', 'wowui.tmLanguage.json');
  const localGrammar = path.join(EXTENSION_DIR, 'syntaxes', 'wowui.tmLanguage.json');
  if (fs.existsSync(canonicalGrammar)) {
    const canonBytes = fs.readFileSync(canonicalGrammar);
    const localBytes = fs.readFileSync(localGrammar);
    if (!canonBytes.equals(localBytes)) {
      throw new Error('Grammar mismatch: tooling/vscode-wowui/syntaxes/wowui.tmLanguage.json differs from tooling/grammars/wowui.tmLanguage.json.');
    }
  }

  const canonicalLangConfig = path.resolve(EXTENSION_DIR, '..', 'grammars', 'wowui.language-configuration.json');
  const localLangConfig = path.join(EXTENSION_DIR, 'language-configuration.json');
  if (fs.existsSync(canonicalLangConfig)) {
    const canonCfgBytes = fs.readFileSync(canonicalLangConfig);
    const localCfgBytes = fs.readFileSync(localLangConfig);
    if (!canonCfgBytes.equals(localCfgBytes)) {
      throw new Error('Language configuration mismatch: tooling/vscode-wowui/language-configuration.json differs from tooling/grammars/wowui.language-configuration.json.');
    }
  }

  const relativeFiles = [
    'extension.js',
    'previewClient.js',
    'previewPanel.js',
    'README.md',
    'CHANGELOG.md',
    'LICENSE',
    'icon.png',
    'language-configuration.json',
    'syntaxes/wowui.tmLanguage.json',
    'snippets/wowui.code-snippets'
  ];

  const extraZipPaths = [];
  let bundledServerZipPath = null;
  let resolvedLspPath = null;
  if (options.bundleLspPath !== undefined && options.bundleLspPath !== null && String(options.bundleLspPath).trim().length > 0) {
    resolvedLspPath = path.resolve(String(options.bundleLspPath));
    if (!fs.existsSync(resolvedLspPath) || !fs.statSync(resolvedLspPath).isFile()) {
      throw new Error(`Bundled LSP executable not found: ${resolvedLspPath}`);
    }
    bundledServerZipPath = `extension/server/${path.basename(resolvedLspPath)}`;
    extraZipPaths.push(bundledServerZipPath);
  }

  const bundledPreviewEntries = [];
  if (options.bundlePreviewDir !== undefined && options.bundlePreviewDir !== null && String(options.bundlePreviewDir).trim().length > 0) {
    const resolvedPreviewDir = path.resolve(String(options.bundlePreviewDir));
    if (!fs.existsSync(resolvedPreviewDir) || !fs.statSync(resolvedPreviewDir).isDirectory()) {
      throw new Error(`Bundled preview directory not found: ${resolvedPreviewDir}`);
    }
    const collected = collectDirectoryFiles(resolvedPreviewDir);
    if (collected.length === 0) {
      throw new Error(`Bundled preview directory is empty: ${resolvedPreviewDir}`);
    }
    for (const file of collected) {
      const zipPath = `extension/preview/${file.relPath}`;
      bundledPreviewEntries.push({
        zipPath,
        fullPath: file.fullPath,
        executable: shouldMarkExecutable(file.fullPath, zipPath)
      });
      extraZipPaths.push(zipPath);
    }
  }

  const entries = [
    { zipPath: '[Content_Types].xml', data: buildContentTypesXml(extraZipPaths) },
    { zipPath: 'extension.vsixmanifest', data: buildVsixManifest(packagedPkg, { targetPlatform }) },
    { zipPath: 'extension/package.json', data: Buffer.from(`${JSON.stringify(packagedPkg, null, 2)}\n`, 'utf8') }
  ];

  for (const rel of relativeFiles) {
    const full = path.join(EXTENSION_DIR, rel);
    if (!fs.existsSync(full)) {
      throw new Error(`Required extension file missing: ${full}`);
    }
    entries.push({
      zipPath: `extension/${rel}`,
      data: fs.readFileSync(full)
    });
  }

  if (bundledServerZipPath && resolvedLspPath) {
    entries.push({
      zipPath: bundledServerZipPath,
      data: fs.readFileSync(resolvedLspPath),
      executable: shouldMarkExecutable(resolvedLspPath, bundledServerZipPath)
    });
  }

  for (const prev of bundledPreviewEntries) {
    entries.push({
      zipPath: prev.zipPath,
      data: fs.readFileSync(prev.fullPath),
      executable: prev.executable
    });
  }

  const archiveBuffer = createZipArchive(entries);
  const defaultFileName = targetPlatform
    ? `${pkg.name}-${targetPlatform}-${effectiveVersion}.vsix`
    : `${pkg.name}-${effectiveVersion}.vsix`;
  const outputPath = options.outputPath
    ? path.resolve(options.outputPath)
    : path.join(EXTENSION_DIR, defaultFileName);

  fs.mkdirSync(path.dirname(outputPath), { recursive: true });
  fs.writeFileSync(outputPath, archiveBuffer);

  // Immediately verify archive structure, CRC-32, OPC [Content_Types].xml compliance, and manifest integrity
  const unpacked = readZipArchive(fs.readFileSync(outputPath));
  const requiredInArchive = [
    '[Content_Types].xml',
    'extension.vsixmanifest',
    'extension/package.json',
    'extension/extension.js',
    'extension/previewClient.js',
    'extension/previewPanel.js',
    'extension/README.md',
    'extension/CHANGELOG.md',
    'extension/LICENSE',
    'extension/icon.png',
    'extension/language-configuration.json',
    'extension/syntaxes/wowui.tmLanguage.json',
    'extension/snippets/wowui.code-snippets'
  ];
  if (bundledServerZipPath) {
    requiredInArchive.push(bundledServerZipPath);
  }
  for (const prev of bundledPreviewEntries) {
    requiredInArchive.push(prev.zipPath);
  }
  for (const req of requiredInArchive) {
    if (!unpacked.has(req)) {
      throw new Error(`VSIX verification failed: missing entry '${req}'.`);
    }
  }
  const archivedIcon = unpacked.get('extension/icon.png');
  if (!archivedIcon || archivedIcon.length < 24 || !archivedIcon.subarray(0, 8).equals(PNG_SIGNATURE)) {
    throw new Error('VSIX verification failed: extension/icon.png is not a valid PNG image.');
  }
  const contentTypesXml = unpacked.get('[Content_Types].xml').toString('utf8');
  if (/Extension="\./.test(contentTypesXml)) {
    throw new Error('VSIX verification failed: [Content_Types].xml Default Extension attributes must not start with a leading period (ECMA-376).');
  }
  if (!contentTypesXml.includes('Extension="png" ContentType="image/png"') || !contentTypesXml.includes('PartName="/extension/LICENSE"')) {
    throw new Error('VSIX verification failed: [Content_Types].xml missing required image/png or /extension/LICENSE entries.');
  }
  const archivedPkg = JSON.parse(unpacked.get('extension/package.json').toString('utf8'));
  const archivedManifestXml = unpacked.get('extension.vsixmanifest').toString('utf8');
  if (archivedPkg.version !== effectiveVersion) {
    throw new Error(`VSIX verification failed: extension/package.json version '${archivedPkg.version}' != expected '${effectiveVersion}'.`);
  }
  if (!archivedManifestXml.includes(`Version="${xmlEscape(effectiveVersion)}"`)) {
    throw new Error(`VSIX verification failed: extension.vsixmanifest missing expected Version="${effectiveVersion}".`);
  }
  if (!archivedManifestXml.includes('<Icon>extension/icon.png</Icon>') || !archivedManifestXml.includes('<License>extension/LICENSE</License>')) {
    throw new Error('VSIX verification failed: extension.vsixmanifest missing <Icon> or <License> metadata elements.');
  }
  if (targetPlatform && !archivedManifestXml.includes(`TargetPlatform="${xmlEscape(targetPlatform)}"`)) {
    throw new Error(`VSIX verification failed: extension.vsixmanifest missing expected TargetPlatform="${targetPlatform}".`);
  }

  return {
    version: effectiveVersion,
    targetPlatform,
    outputPath,
    sizeBytes: archiveBuffer.length,
    entries: Array.from(unpacked.keys())
  };
}

if (require.main === module) {
  const args = process.argv.slice(2);
  let outputPath = null;
  let bundleLspPath = null;
  let bundlePreviewDir = null;
  let targetPlatform = null;
  let version = null;
  let autoVersion = true;
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '-o' || args[i] === '--out') {
      if (!args[i + 1]) {
        console.error('Error: --out requires a target file path.');
        process.exit(1);
      }
      outputPath = args[++i];
    } else if (args[i] === '--bundle-lsp') {
      if (!args[i + 1]) {
        console.error('Error: --bundle-lsp requires a path to wowui-lsp executable.');
        process.exit(1);
      }
      bundleLspPath = args[++i];
    } else if (args[i] === '--bundle-preview') {
      if (!args[i + 1]) {
        console.error('Error: --bundle-preview requires a directory containing WowUI.PreviewHost binaries.');
        process.exit(1);
      }
      bundlePreviewDir = args[++i];
    } else if (args[i] === '--target') {
      if (!args[i + 1]) {
        console.error('Error: --target requires a VS Code target platform (e.g. win32-x64, linux-x64, darwin-arm64).');
        process.exit(1);
      }
      targetPlatform = args[++i];
    } else if (args[i] === '--version') {
      if (!args[i + 1]) {
        console.error('Error: --version requires a 3-part SemVer string (e.g. 0.3.2).');
        process.exit(1);
      }
      version = args[++i];
    } else if (args[i] === '--no-auto-version') {
      autoVersion = false;
    } else {
      console.error(`Error: unknown argument '${args[i]}'.`);
      process.exit(1);
    }
  }

  try {
    const result = packageVsix({ outputPath, bundleLspPath, bundlePreviewDir, targetPlatform, version, autoVersion });
    const targetTag = result.targetPlatform ? `, target=${result.targetPlatform}` : '';
    console.log(`Packaged VSIX: ${result.outputPath} (v${result.version}${targetTag}, ${result.sizeBytes} bytes, ${result.entries.length} entries)`);
    for (const entry of result.entries) {
      console.log(`  - ${entry}`);
    }
  } catch (err) {
    console.error(`VSIX packaging failed: ${err.message}`);
    process.exit(1);
  }
}

module.exports = {
  packageVsix,
  readZipArchive,
  createZipArchive,
  resolvePackageVersion,
  buildContentTypesXml,
  buildVsixManifest,
  VALID_TARGET_PLATFORMS
};
