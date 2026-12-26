'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');

const tool = 'eng/openapi-offline/bin/Release/net10.0/OpenApiOffline.dll';
const root = path.resolve('artifacts/native-openapi');
for (const version of ['3.0', '3.1']) {
  test('offline delivery from native ' + version + ' preserves the source and its schema semantics', () => {
    const input = path.join(root, version, 'openapi-native.json');
    const json = fs.readFileSync(input, 'utf8');
    const type = version === '3.1' ? 'null / string' : 'string / null';
    for (const preset of ['Full', 'Reading']) {
      const out = path.join(root, 'offline', version, preset);
      const files = execFileSync('dotnet', [tool, input, out, preset], { encoding: 'utf8' });
      const read = ext => {
        const file = path.join(out, 'openapi-native.' + ext);
        assert.ok(files.trim().split(/\r?\n/).includes(file));
        return fs.readFileSync(file, 'utf8');
      };
      const html = read('html');
      const md = read('md');
      assert.ok(html.includes('<td>note</td><td>否</td><td>' + type + '</td>'));
      assert.ok(md.includes('| note | 否 | ' + type + ' |'));
      assert.ok(html.includes('card → <a href="#schema-PaymentCard">PaymentCard</a>'));
      assert.ok(md.includes('cash → [PaymentCash](#schema-PaymentCash)'));
      assert.ok(md.includes('| file | 是 | [IFormFile](#schema-IFormFile) |'));
      assert.ok(html.includes('<td>file</td><td>是</td><td><a href="#schema-IFormFile">IFormFile</a>'));
      assert.ok(!md.includes('| 200 | OK | {} |'));
      assert.ok(!html.includes('<td>200</td><td>OK</td><td>{}</td>'));
      for (const text of [html, md]) {
        assert.match(text, /id 示例[\s\S]{0,60}42/);
        assert.ok(text.includes('替代版本：v2'));
        assert.ok(text.includes('https://example.test/migrate'));
        assert.equal(text.includes('完整文档与模型定义'), preset === 'Full');
      }
      assert.equal(md.includes(json), preset === 'Full');
    }
    assert.equal(fs.readFileSync(input, 'utf8'), json);
  });
}
