import { describe, expect, test } from 'bun:test';
import fs from 'fs';
import os from 'os';
import path from 'path';

const EXT_DIR = path.resolve(import.meta.dir, '..');
const REPO_ROOT = path.resolve(EXT_DIR, '..', '..');
const VS_EXT_DIR = path.join(REPO_ROOT, 'tooling', 'vs-wowui');
const PNG_SIGNATURE = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

const {
  packageVsix,
  readZipArchive
} = require(path.join(EXT_DIR, 'scripts', 'package-vsix.js'));

function readPngDimensions(filePath) {
  const buf = fs.readFileSync(filePath);
  expect(buf.length).toBeGreaterThanOrEqual(24);
  expect(buf.subarray(0, 8).equals(PNG_SIGNATURE)).toBe(true);
  expect(buf.subarray(12, 16).toString('ascii')).toBe('IHDR');
  return {
    width: buf.readUInt32BE(16),
    height: buf.readUInt32BE(20),
    colorType: buf[25]
  };
}

describe('WowUI Marketplace Packaging & Release Readiness (M27-03)', () => {
  test('tooling/vscode-wowui/package.json contains complete VS Code Marketplace metadata', () => {
    const pkg = JSON.parse(fs.readFileSync(path.join(EXT_DIR, 'package.json'), 'utf8'));

    expect(pkg.version).toBe('0.3.2');
    expect(pkg.publisher).toBe('wowui');
    expect(pkg.license).toBe('MIT');
    expect(pkg.repository).toEqual({
      type: 'git',
      url: 'https://github.com/joesdu/wow-ui.git'
    });
    expect(pkg.homepage).toBe('https://joesdu.github.io/wow-ui/');
    expect(pkg.bugs?.url).toBe('https://github.com/joesdu/wow-ui/issues');
    expect(Array.isArray(pkg.keywords)).toBe(true);
    expect(pkg.keywords.length).toBeGreaterThanOrEqual(5);
    expect(pkg.keywords).toContain('wowui');
    expect(pkg.icon).toBe('icon.png');
    expect(pkg.galleryBanner).toEqual({ color: '#0F172A', theme: 'dark' });
    expect(pkg.qna).toBe('marketplace');
  });

  test('VS Code LICENSE, CHANGELOG.md, and 128x128 RGBA PNG icon.png are valid', () => {
    const licenseText = fs.readFileSync(path.join(EXT_DIR, 'LICENSE'), 'utf8');
    expect(licenseText).toContain('MIT License');
    expect(licenseText).toContain('Permission is hereby granted, free of charge');

    const changelogText = fs.readFileSync(path.join(EXT_DIR, 'CHANGELOG.md'), 'utf8');
    expect(changelogText).toContain('0.3.2');
    expect(changelogText).toContain('0.2.0-beta.1');

    const dims = readPngDimensions(path.join(EXT_DIR, 'icon.png'));
    expect(dims.width).toBe(128);
    expect(dims.height).toBe(128);
    expect(dims.colorType).toBe(6); // RGBA
  });

  test('package-vsix.js --target win32-x64 --version 0.3.2 --no-auto-version produces Marketplace-ready OPC .vsix', () => {
    const tmpOut = path.join(os.tmpdir(), `wowui-vscode-marketplace-${Date.now()}.vsix`);
    try {
      const cliProc = Bun.spawnSync([
        'bun', 'run', path.join(EXT_DIR, 'scripts', 'package-vsix.js'),
        '--target', 'win32-x64',
        '--version', '0.3.2',
        '--no-auto-version',
        '--out', tmpOut
      ]);
      expect(cliProc.exitCode).toBe(0);
      expect(fs.existsSync(tmpOut)).toBe(true);

      const files = readZipArchive(fs.readFileSync(tmpOut));
      expect(files.has('[Content_Types].xml')).toBe(true);
      expect(files.has('extension.vsixmanifest')).toBe(true);
      expect(files.has('extension/package.json')).toBe(true);
      expect(files.has('extension/LICENSE')).toBe(true);
      expect(files.has('extension/CHANGELOG.md')).toBe(true);
      expect(files.has('extension/icon.png')).toBe(true);

      const iconBuf = files.get('extension/icon.png');
      expect(iconBuf.subarray(0, 8).equals(PNG_SIGNATURE)).toBe(true);

      const contentTypesXml = files.get('[Content_Types].xml').toString('utf8');
      expect(contentTypesXml).toContain('Extension="png" ContentType="image/png"');
      expect(contentTypesXml).toContain('PartName="/extension/LICENSE" ContentType="text/plain"');
      expect(/Extension="\./.test(contentTypesXml)).toBe(false);

      const manifestXml = files.get('extension.vsixmanifest').toString('utf8');
      expect(manifestXml).toContain('Version="0.3.2"');
      expect(manifestXml).toContain('TargetPlatform="win32-x64"');
      expect(manifestXml).toContain('<Icon>extension/icon.png</Icon>');
      expect(manifestXml).toContain('<License>extension/LICENSE</License>');
      expect(manifestXml).toContain('Type="Microsoft.VisualStudio.Services.Content.Changelog" Path="extension/CHANGELOG.md"');
      expect(manifestXml).toContain('Type="Microsoft.VisualStudio.Services.Content.License" Path="extension/LICENSE"');
      expect(manifestXml).toContain('Type="Microsoft.VisualStudio.Services.Icons.Default" Path="extension/icon.png"');

      const archivedPkg = JSON.parse(files.get('extension/package.json').toString('utf8'));
      expect(archivedPkg.version).toBe('0.3.2');
      expect(archivedPkg.icon).toBe('icon.png');
      expect(archivedPkg.license).toBe('MIT');
    } finally {
      if (fs.existsSync(tmpOut)) fs.unlinkSync(tmpOut);
    }
  });

  test('package-vsix.js supports --bundle-preview <dir> and validates invalid --target / missing preview dir', () => {
    const tmpPreviewDir = fs.mkdtempSync(path.join(os.tmpdir(), 'wowui-preview-bundle-'));
    const tmpOut = path.join(os.tmpdir(), `wowui-vscode-preview-bundle-${Date.now()}.vsix`);
    try {
      fs.mkdirSync(path.join(tmpPreviewDir, 'runtimes'), { recursive: true });
      fs.writeFileSync(path.join(tmpPreviewDir, 'wowui-preview-host'), 'stub-binary', 'utf8');
      fs.writeFileSync(path.join(tmpPreviewDir, 'WowUI.PreviewHost.dll'), 'stub-dll', 'utf8');
      fs.writeFileSync(path.join(tmpPreviewDir, 'runtimes', 'libtest.so'), 'stub-so', 'utf8');

      const res = packageVsix({
        outputPath: tmpOut,
        targetPlatform: 'linux-x64',
        bundlePreviewDir: tmpPreviewDir,
        version: '0.3.2',
        autoVersion: false
      });
      expect(res.targetPlatform).toBe('linux-x64');

      const files = readZipArchive(fs.readFileSync(tmpOut));
      expect(files.has('extension/preview/wowui-preview-host')).toBe(true);
      expect(files.has('extension/preview/WowUI.PreviewHost.dll')).toBe(true);
      expect(files.has('extension/preview/runtimes/libtest.so')).toBe(true);

      const contentTypesXml = files.get('[Content_Types].xml').toString('utf8');
      expect(contentTypesXml).toContain('Extension="dll"');
      expect(contentTypesXml).toContain('Extension="so"');
      expect(contentTypesXml).toContain('PartName="/extension/preview/wowui-preview-host"');
      expect(/Extension="\./.test(contentTypesXml)).toBe(false);

      const manifestXml = files.get('extension.vsixmanifest').toString('utf8');
      expect(manifestXml).toContain('TargetPlatform="linux-x64"');

      expect(() => packageVsix({ outputPath: tmpOut, targetPlatform: 'bogus-os' })).toThrow(/Invalid --target/i);
      expect(() => packageVsix({ outputPath: tmpOut, bundlePreviewDir: path.join(tmpPreviewDir, 'missing') })).toThrow(/not found/i);
    } finally {
      if (fs.existsSync(tmpOut)) fs.unlinkSync(tmpOut);
      fs.rmSync(tmpPreviewDir, { recursive: true, force: true });
    }
  });

  test('Visual Studio Marketplace assets (LICENSE, icon.png, source.extension.vsixmanifest, publishManifest.json, csproj) are ready', () => {
    const vsLicense = fs.readFileSync(path.join(VS_EXT_DIR, 'LICENSE'), 'utf8');
    expect(vsLicense).toContain('MIT License');

    const vsIconDims = readPngDimensions(path.join(VS_EXT_DIR, 'icon.png'));
    expect(vsIconDims.width).toBe(128);
    expect(vsIconDims.height).toBe(128);
    expect(fs.readFileSync(path.join(VS_EXT_DIR, 'icon.png')).equals(fs.readFileSync(path.join(EXT_DIR, 'icon.png')))).toBe(true);

    const vsManifest = fs.readFileSync(path.join(VS_EXT_DIR, 'source.extension.vsixmanifest'), 'utf8');
    expect(vsManifest).toContain('<MoreInfo>https://github.com/joesdu/wow-ui</MoreInfo>');
    expect(vsManifest).toContain('<License>LICENSE</License>');
    expect(vsManifest).toContain('<GettingStartedGuide>https://joesdu.github.io/wow-ui/</GettingStartedGuide>');
    expect(vsManifest).toContain('<ReleaseNotes>https://github.com/joesdu/wow-ui/blob/main/CHANGELOG.md</ReleaseNotes>');
    expect(vsManifest).toContain('<Icon>icon.png</Icon>');
    // Enforce PackageManifestSchema.Metadata.xsd <xs:sequence> order
    expect(vsManifest.indexOf('<MoreInfo>')).toBeLessThan(vsManifest.indexOf('<License>'));
    expect(vsManifest.indexOf('<License>')).toBeLessThan(vsManifest.indexOf('<GettingStartedGuide>'));
    expect(vsManifest.indexOf('<GettingStartedGuide>')).toBeLessThan(vsManifest.indexOf('<ReleaseNotes>'));
    expect(vsManifest.indexOf('<ReleaseNotes>')).toBeLessThan(vsManifest.indexOf('<Icon>'));
    expect(vsManifest.indexOf('<Icon>')).toBeLessThan(vsManifest.indexOf('<Tags>'));

    const vsCsproj = fs.readFileSync(path.join(VS_EXT_DIR, 'WowUI.VisualStudio.csproj'), 'utf8');
    expect(vsCsproj).toContain('<Content Include="LICENSE">');
    expect(vsCsproj).toContain('<Content Include="icon.png">');

    const publishManifest = JSON.parse(fs.readFileSync(path.join(VS_EXT_DIR, 'publishManifest.json'), 'utf8'));
    expect(publishManifest.$schema).toBe('http://json.schemastore.org/vsix-publish');
    expect(publishManifest.identity?.internalName).toBe('WowUI.VisualStudio');
    expect(publishManifest.publisher).toBe('wowui');
    expect(Array.isArray(publishManifest.categories)).toBe(true);
    expect(publishManifest.categories.length).toBeGreaterThanOrEqual(1);
    expect(publishManifest.overview).toBe('README.md');
    expect(publishManifest.priceCategory).toBe('free');
    expect(publishManifest.qna).toBe(true);
    expect(publishManifest.repo).toBe('https://github.com/joesdu/wow-ui');
  });
});
