'use strict';
const { test } = require('node:test');
const { promisify } = require('node:util');
const exec = promisify(require('node:child_process').execFile);
const startHost = require('../samples/start-host.cjs');

test('generated clients exercise polymorphism, uploads and JSON models over Kestrel', async t => {
  const dll = 'tests/NativeSdkConsumer/bin/Release/net10.0/NativeSdkConsumer.dll';
  const address = await startHost(t, 'dotnet', [dll, '--serve-sdk'], process.cwd());
  await t.test('C#', () => exec('dotnet', [dll, address], { timeout: 30000 }));
  await t.test('TypeScript', () => exec(process.execPath,
    ['artifacts/native-openapi/compiled/tests/SdkConsumer.TypeScript/native.js', address], { timeout: 30000 }));
  await t.test('3.1 TypeScript values', () => exec(process.execPath,
    ['artifacts/native-openapi/compiled/tests/SdkConsumer.TypeScript/values31.js', address], { timeout: 30000 }));
  await t.test('3.1 TypeScript inherited notices', () => exec(process.execPath,
    ['artifacts/native-openapi/compiled/tests/SdkConsumer.TypeScript/notices31.js', address], { timeout: 30000 }));
  await t.test('3.1 C# error responses', () => exec('dotnet', [dll, address, '--errors'], { timeout: 30000 }));
  await t.test('3.1 TypeScript error responses', () => exec(process.execPath,
    ['artifacts/native-openapi/compiled/tests/SdkConsumer.TypeScript/errors31.js', address], { timeout: 30000 }));
});
