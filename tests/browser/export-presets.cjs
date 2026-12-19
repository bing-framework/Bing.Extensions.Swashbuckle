'use strict';
// 离线 HTML 导出预设回归：node export-presets.cjs <full.html> <reading.html>
// Full 必须保留原始定义/附录；Reading 必须移除这些内容但保留示例、搜索和锚点。
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { pathToFileURL } = require('node:url');

const fullFile = process.argv[2] && path.resolve(process.argv[2]);
const readingFile = process.argv[3] && path.resolve(process.argv[3]);
if (!fullFile || !readingFile) {
  console.error('用法: node tests/browser/export-presets.cjs <full.html> <reading.html>');
  process.exit(2);
}
for (const file of [fullFile, readingFile])
  assert.ok(fs.existsSync(file), `缺少导出文件: ${file}`);

const normalize = text => text.replace(/\s+/g, ' ').trim();

async function inspect(page) {
  return page.evaluate(() => {
    const decode = value => {
      try { return decodeURIComponent(value); } catch { return value; }
    };
    const deadLinks = [...document.querySelectorAll('a[href^="#"]')]
      .filter(link => {
        const raw = link.getAttribute('href').slice(1);
        if (!raw) return false;
        return !document.getElementById(decode(raw)) && !document.getElementById(raw);
      })
      .map(link => link.getAttribute('href'));
    const summaries = [...document.querySelectorAll('details > summary')];
    const notes = [...document.querySelectorAll('header p.note')];
    return {
      text: document.body.textContent,
      hasAppendix: !!document.getElementById('complete-document'),
      rawCount: document.querySelectorAll('[data-export-raw]').length,
      navRawCount: document.querySelectorAll('nav [data-export-raw]').length,
      rawOps: [...document.querySelectorAll('details[data-export-raw] pre')].map(item => item.textContent),
      rawModels: [...document.querySelectorAll('div[data-export-raw] pre')].map(item => item.textContent),
      rawDocument: document.querySelector('#complete-document pre')?.textContent || '',
      examples: summaries.filter(item => item.textContent.trim() === '示例').length,
      note: notes.length ? notes[notes.length - 1].textContent : '',
      overflow: document.documentElement.scrollWidth > window.innerWidth + 1,
      operations: document.querySelectorAll('article[id^="operation-"]').length,
      schemas: document.querySelectorAll('[data-schema]').length,
      deadLinks,
    };
  });
}

async function visit(browser, file, viewport, mobile) {
  const context = await browser.newContext({ viewport, hasTouch: mobile, isMobile: mobile });
  const external = [];
  const errors = [];
  await context.route('**/*', route => {
    const url = route.request().url();
    if (/^https?:/i.test(url)) { external.push(url); return route.abort(); }
    return route.continue();
  });
  const page = await context.newPage();
  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => { if (message.type() === 'error') errors.push('console: ' + message.text()); });
  await page.goto(pathToFileURL(file).href, { waitUntil: 'load' });
  const info = await inspect(page);
  info.external = external;
  info.errors = errors;
  return { page, context, info };
}

async function clickOrTap(page, locator, mobile) {
  if (mobile) await locator.tap();
  else await locator.click();
}

async function testOperationJump(page, mobile) {
  const articles = page.locator('article[id^="operation-"]');
  const count = await articles.count();
  assert.ok(count > 0, '缺少可供跳转的操作');
  const id = await articles.first().getAttribute('id');
  await page.fill('#search', '__no_such_operation__');
  assert.equal(await articles.first().isHidden(), true, '搜索应先隐藏操作');
  const link = page.locator(`nav a[href="#${id}"]`).first();
  await clickOrTap(page, link, mobile);
  await page.waitForFunction(target => {
    const article = document.getElementById(target);
    if (!article || article.hidden) return false;
    const rect = article.getBoundingClientRect();
    return rect.top < window.innerHeight && rect.bottom > 0;
  }, id, { timeout: 5000 });
  assert.equal(await page.inputValue('#search'), '', '操作跳转应清空搜索');
}

async function testSchemaJump(page, mobile) {
  const target = await page.evaluate(() => {
    const decode = value => { try { return decodeURIComponent(value); } catch { return value; } };
    const link = [...document.querySelectorAll('a[href^="#schema-"]')]
      .find(item => item.getClientRects().length > 0);
    return link ? decode(link.getAttribute('href').slice(1)) : null;
  });
  assert.ok(target, '缺少可见的模型锚点链接，无法验证跳转');
  await page.fill('#schema-search', '__no_such_schema__');
  assert.equal(await page.locator('[data-schema]').first().isHidden(), true, '搜索应先隐藏模型');
  const link = await page.evaluateHandle(id => [...document.querySelectorAll('a[href^="#schema-"]')]
    .find(item => {
      let href = item.getAttribute('href').slice(1);
      try { href = decodeURIComponent(href); } catch { }
      return href === id;
    }), target);
  const element = link.asElement();
  assert.ok(element, '缺少模型锚点链接，无法验证跳转');
  await clickOrTap(page, element, mobile);
  await page.waitForFunction(id => {
    const item = document.getElementById(id);
    if (!item || item.hidden || !item.open) return false;
    const rect = item.getBoundingClientRect();
    return rect.top < window.innerHeight && rect.bottom > 0;
  }, target, { timeout: 5000 });
  assert.equal(await page.inputValue('#schema-search'), '', '模型跳转应清空搜索');
}

function assertReading(full, reading) {
  assert.equal(reading.hasAppendix, false, '阅读版不应包含完整文档附录');
  assert.equal(reading.rawCount, 0, '阅读版不应保留 data-export-raw 原始定义');
  assert.equal(reading.navRawCount, 0, '阅读版目录不应保留原始文档链接');
  assert.equal(reading.rawOps.length, 0, '阅读版不应保留原始操作 JSON');
  assert.equal(reading.rawModels.length, 0, '阅读版不应保留原始模型 JSON');
  assert.equal(reading.rawDocument, '', '阅读版不应保留原始文档 JSON');
  assert.equal(reading.deadLinks.length, 0, `阅读版存在目录死链: ${reading.deadLinks.join(', ')}`);
  assert.ok(!/"openapi"\s*:/.test(reading.text), '阅读版不应包含原始 OpenAPI 文档');
  assert.ok(!/"swagger"\s*:/.test(reading.text), '阅读版不应包含原始 Swagger 文档');
  assert.equal(reading.examples, full.examples, '阅读版应保留与完整版一致的示例');
  assert.ok(reading.operations > 0 && reading.schemas > 0, '阅读版应保留操作和模型内容');
  assert.ok(!reading.note.includes('安全声明'), '阅读版介绍不应暗示原始安全定义可查');

  const readingText = normalize(reading.text);
  for (const raw of [...full.rawOps, ...full.rawModels, full.rawDocument]) {
    const value = normalize(raw);
    if (value.length > 80) assert.ok(!readingText.includes(value), '阅读版仍包含原始 JSON 片段');
  }
}

function assertFull(full) {
  assert.equal(full.hasAppendix, true, '完整版应保留正文末尾的完整文档附录');
  assert.ok(full.rawDocument.length > 0, '完整版附录应包含原始文档');
  assert.equal(full.rawOps.length, full.operations, '每个操都应标记原始定义');
  assert.equal(full.rawModels.length, full.schemas, '每个模型都应标记原始定义');
  assert.ok(full.navRawCount > 0, '完整版目录原始文档链接应带标记');
  assert.equal(full.deadLinks.length, 0, `完整版存在目录死链: ${full.deadLinks.join(', ')}`);
}

(async () => {
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined });
  try {
    for (const { label, viewport, mobile } of [
      { label: 'desktop', viewport: { width: 1365, height: 900 }, mobile: false },
      { label: 'touch-390x844', viewport: { width: 390, height: 844 }, mobile: true },
    ]) {
      const full = await visit(browser, fullFile, viewport, mobile);
      const reading = await visit(browser, readingFile, viewport, mobile);
      try {
        assertReading(full.info, reading.info);
        assertFull(full.info);
        for (const item of [full, reading]) {
          assert.equal(item.info.errors.length, 0, `${label} 页面异常: ${item.info.errors.join('; ')}`);
          assert.equal(item.info.external.length, 0, `${label} 外部请求: ${item.info.external.join(', ')}`);
          assert.equal(item.info.overflow, false, `${label} 出现横向溢出`);
          await testOperationJump(item.page, mobile);
          await testSchemaJump(item.page, mobile);
        }
      } finally {
        await full.context.close();
        await reading.context.close();
      }
      console.log(`PASS ${label}`);
    }
    console.log('PASS export presets');
  } finally {
    await browser.close();
  }
})().catch(error => {
  console.error(error.stack || error);
  process.exit(1);
});
