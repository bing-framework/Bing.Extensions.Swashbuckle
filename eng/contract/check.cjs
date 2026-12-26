'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

// 目录模式使用导出的 JSON（避免同一文档的 YAML 被重复检查）；单文件支持 JSON/YAML。
function documents(input) {
  const resolved = path.resolve(input);
  if (!fs.statSync(resolved).isDirectory()) return [resolved];
  const files = fs.readdirSync(resolved).filter(name => name.endsWith('.json')).sort()
    .map(name => path.join(resolved, name));
  if (!files.length) throw new Error(`No JSON documents found: ${resolved}`);
  return files;
}

function execute(command, args) {
  const result = spawnSync(command, args, { encoding: 'utf8', maxBuffer: 20 * 1024 * 1024, timeout: 60000, windowsHide: true });
  if (result.error) throw result.error;
  if (result.signal) throw new Error(`${command} terminated by ${result.signal}`);
  return { exitCode: result.status, stdout: result.stdout || '', stderr: result.stderr || '' };
}

function defaultOasdiff() {
  const os = { win32: 'windows', linux: 'linux', darwin: 'darwin' }[process.platform];
  const arch = process.platform === 'darwin' ? 'all' : { x64: 'amd64', arm64: 'arm64' }[process.arch];
  if (!os || !arch) throw new Error('Unsupported oasdiff platform; provide --oasdiff explicitly.');
  return path.resolve(__dirname, '../../artifacts/tools/oasdiff/1.34.1', `${os}-${arch}`, process.platform === 'win32' ? 'oasdiff.exe' : 'oasdiff');
}

function check({ current, baseline, output, oasdiff = defaultOasdiff() }) {
  if (!current || !output) throw new Error('Usage: node eng/contract/check.cjs --current <file|directory> --output <reports> [--baseline <file|directory>] [--oasdiff <executable>]');
  const outputDirectory = path.resolve(output);
  // 报告目录和输入目录分开，避免后续目录检查把上次报告当成文档。
  for (const input of [current, baseline].filter(Boolean)) {
    const file = path.resolve(input);
    const info = fs.statSync(file, { throwIfNoEntry: false });
    const inputDirectory = info?.isDirectory() ? file : path.dirname(file);
    if (file === outputDirectory || (info && inputDirectory === outputDirectory))
      throw new Error('Report output must be separate from document directories.');
  }
  fs.mkdirSync(outputDirectory, { recursive: true });
  const report = {
    tools: { spectral: '6.17.0', oasdiff: baseline ? '1.34.1' : null },
    lint: [], breaking: [],
    compatibility: baseline ? 'PASS' : 'NOT_RUN_NO_BASELINE',
    passed: true
  };
  try {
  const currentFiles = documents(current);
  const baselineFiles = baseline ? documents(baseline) : [];
  const isDirectory = fs.statSync(path.resolve(current)).isDirectory();
  if (baseline && fs.statSync(path.resolve(baseline)).isDirectory() !== isDirectory)
    throw new Error('Current and baseline must both be files or both be directories.');
  const spectral = require.resolve('@stoplight/spectral-cli/dist/index.js');
  for (let index = 0; index < currentFiles.length; index++) {
    const file = currentFiles[index];
    const reportFile = path.join(outputDirectory, `lint-${index}.json`);
    const result = execute(process.execPath, [spectral, 'lint', file, '--ruleset', path.join(__dirname, '.spectral.yaml'),
      '--format', 'json', '--output', reportFile, '--fail-severity', 'error']);
    report.lint.push({ file, report: reportFile, ...result });
    if (result.exitCode !== 0) report.passed = false;
  }
  if (baseline) {
    const version = execute(oasdiff, ['--version']);
    if (version.exitCode !== 0 || !/\b1\.34\.1\b/.test(version.stdout + version.stderr))
      throw new Error('Expected pinned oasdiff 1.34.1. Run eng/contract/install-tools.ps1.');
    const currentByName = new Map(currentFiles.map(file => [path.basename(file), file]));
    for (let index = 0; index < baselineFiles.length; index++) {
      const base = baselineFiles[index];
      const revision = isDirectory ? currentByName.get(path.basename(base)) : currentFiles[0];
      if (!revision) {
        report.breaking.push({ baseline: base, status: 'DOCUMENT_REMOVED', exitCode: 1 });
        report.passed = false;
        continue;
      }
      const result = execute(oasdiff, ['breaking', base, revision, '--format', 'json', '--fail-on', 'ERR']);
      const reportFile = path.join(outputDirectory, `breaking-${index}.json`);
      // 工具错误的 stderr 也保存在 summary，不把解析失败伪装成空差异。
      fs.writeFileSync(reportFile, result.stdout, 'utf8');
      report.breaking.push({ baseline: base, current: revision, report: reportFile, ...result });
      if (result.exitCode !== 0) report.passed = false;
    }
    report.compatibility = report.breaking.every(item => item.exitCode === 0) ? 'PASS' : 'FAIL';
  }
  report.status = report.passed ? 'PASS' : 'FAIL';
  return report;
  } catch (error) {
    report.status = 'TOOL_ERROR';
    report.passed = false;
    report.error = error.message;
    if (baseline) report.compatibility = 'NOT_COMPLETED';
    throw error;
  } finally {
    fs.writeFileSync(path.join(outputDirectory, 'summary.json'), JSON.stringify(report, null, 2) + '\n');
  }
}

if (require.main === module) {
  try {
    const options = {};
    const known = new Set(['current', 'baseline', 'output', 'oasdiff']);
    for (let index = 2; index < process.argv.length; index += 2) {
      const key = process.argv[index].replace(/^--/, '');
      if (!known.has(key) || !process.argv[index + 1]) throw new Error(`Invalid argument: ${process.argv[index]}`);
      options[key] = process.argv[index + 1];
    }
    const report = check(options);
    console.log(`OpenAPI lint: ${report.lint.every(item => item.exitCode === 0) ? 'PASS' : 'FAIL'}; compatibility: ${report.compatibility}`);
    console.log(path.resolve(options.output, 'summary.json'));
    process.exitCode = report.passed ? 0 : 1;
  } catch (error) { console.error(error.message); process.exitCode = 2; }
}
module.exports = { check };
