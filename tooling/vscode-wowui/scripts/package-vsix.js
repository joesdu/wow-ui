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
let lastAutoPatch = 0;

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
    centralHeader.writeUInt16LE(20, 4); // version made by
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
    centralHeader.writeUInt32LE(0, 38); // external attrs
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

function buildContentTypesXml(bundledServerZipPath) {
  let extra = '';
  if (bundledServerZipPath) {
    const ext = path.extname(bundledServerZipPath).replace(/^\./, '');
    if (ext.length > 0) {
      extra = `\n  <Default Extension="${xmlEscape(ext)}" ContentType="application/octet-stream"/>`;
    } else {
      extra = `\n  <Override PartName="/${xmlEscape(bundledServerZipPath)}" ContentType="application/octet-stream"/>`;
    }
  }
  return `<?xml version="1.0" encoding="utf-8"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
  <Default Extension="json" ContentType="application/json"/>
  <Default Extension="code-snippets" ContentType="application/json"/>
  <Default Extension="js" ContentType="application/javascript"/>
  <Default Extension="md" ContentType="text/markdown"/>
  <Default Extension="vsixmanifest" ContentType="text/xml"/>${extra}
</Types>
`;
}

function buildVsixManifest(pkg) {
  const categories = (pkg.categories || []).join(',');
  return `<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011" xmlns:d="http://schemas.microsoft.com/developer/vsx-schema-design/2011">
  <Metadata>
    <Identity Language="en-US" Id="${xmlEscape(pkg.name)}" Version="${xmlEscape(pkg.version)}" Publisher="${xmlEscape(pkg.publisher)}" />
    <DisplayName>${xmlEscape(pkg.displayName || pkg.name)}</DisplayName>
    <Description xml:space="preserve">${xmlEscape(pkg.description || '')}</Description>
    <Categories>${xmlEscape(categories)}</Categories>
    <GalleryFlags>Public</GalleryFlags>
    <Properties>
      <Property Id="Microsoft.VisualStudio.Code.Engine" Value="${xmlEscape(pkg.engines?.vscode || '^1.95.0')}" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionDependencies" Value="" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionPack" Value="" />
      <Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="workspace" />
    </Properties>
  </Metadata>
  <Installation>
    <InstallationTarget Id="Microsoft.VisualStudio.Code" />
  </Installation>
  <Dependencies />
  <Assets>
    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true" />
    <Asset Type="Microsoft.VisualStudio.Services.Content.Details" Path="extension/README.md" Addressable="true" />
  </Assets>
</PackageManifest>
`;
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
    'language-configuration.json',
    'syntaxes/wowui.tmLanguage.json',
    'snippets/wowui.code-snippets'
  ];

  let bundledServerZipPath = null;
  if (options.bundleLspPath !== undefined && options.bundleLspPath !== null && String(options.bundleLspPath).trim().length > 0) {
    const resolvedLsp = path.resolve(String(options.bundleLspPath));
    if (!fs.existsSync(resolvedLsp) || !fs.statSync(resolvedLsp).isFile()) {
      throw new Error(`Bundled LSP executable not found: ${resolvedLsp}`);
    }
    bundledServerZipPath = `extension/server/${path.basename(resolvedLsp)}`;
    options = { ...options, bundleLspPath: resolvedLsp };
  }

  const entries = [
    { zipPath: '[Content_Types].xml', data: buildContentTypesXml(bundledServerZipPath) },
    { zipPath: 'extension.vsixmanifest', data: buildVsixManifest(packagedPkg) },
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

  if (bundledServerZipPath) {
    entries.push({
      zipPath: bundledServerZipPath,
      data: fs.readFileSync(options.bundleLspPath)
    });
  }

  const archiveBuffer = createZipArchive(entries);
  const outputPath = options.outputPath
    ? path.resolve(options.outputPath)
    : path.join(EXTENSION_DIR, `${pkg.name}-${effectiveVersion}.vsix`);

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
    'extension/language-configuration.json',
    'extension/syntaxes/wowui.tmLanguage.json',
    'extension/snippets/wowui.code-snippets'
  ];
  if (bundledServerZipPath) {
    requiredInArchive.push(bundledServerZipPath);
  }
  for (const req of requiredInArchive) {
    if (!unpacked.has(req)) {
      throw new Error(`VSIX verification failed: missing entry '${req}'.`);
    }
  }
  const contentTypesXml = unpacked.get('[Content_Types].xml').toString('utf8');
  if (/Extension="\./.test(contentTypesXml)) {
    throw new Error('VSIX verification failed: [Content_Types].xml Default Extension attributes must not start with a leading period (ECMA-376).');
  }
  const archivedPkg = JSON.parse(unpacked.get('extension/package.json').toString('utf8'));
  const archivedManifestXml = unpacked.get('extension.vsixmanifest').toString('utf8');
  if (archivedPkg.version !== effectiveVersion) {
    throw new Error(`VSIX verification failed: extension/package.json version '${archivedPkg.version}' != expected '${effectiveVersion}'.`);
  }
  if (!archivedManifestXml.includes(`Version="${xmlEscape(effectiveVersion)}"`)) {
    throw new Error(`VSIX verification failed: extension.vsixmanifest missing expected Version="${effectiveVersion}".`);
  }

  return {
    version: effectiveVersion,
    outputPath,
    sizeBytes: archiveBuffer.length,
    entries: Array.from(unpacked.keys())
  };
}

if (require.main === module) {
  const args = process.argv.slice(2);
  let outputPath = null;
  let bundleLspPath = null;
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
    const result = packageVsix({ outputPath, bundleLspPath, version, autoVersion });
    console.log(`Packaged VSIX: ${result.outputPath} (v${result.version}, ${result.sizeBytes} bytes, ${result.entries.length} entries)`);
    for (const entry of result.entries) {
      console.log(`  - ${entry}`);
    }
  } catch (err) {
    console.error(`VSIX packaging failed: ${err.message}`);
    process.exit(1);
  }
}

module.exports = { packageVsix, readZipArchive, createZipArchive, resolvePackageVersion };
