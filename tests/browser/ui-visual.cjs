'use strict';
// node tests/browser/ui-visual.cjs <三套 UI 共存的文档根地址> [Api_v10 示例的 /docs 地址]
// 默认检查共存宿主，传入第二个地址时额外核对示例的自定义模板。
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { chromium } = require('playwright');

const base = process.argv[2]?.replace(/\/+$/, '');
const sample = process.argv[3]?.replace(/\/+$/, '');
assert.ok(base, 'Usage: node ui-visual.cjs <combined-docs-url> [api-v10-docs-url]');

async function signIn(page, user, password) {
  await page.locator('[name=userName]').fill(user);
  await page.locator('[name=password]').fill(password);
  await page.locator('button[type=submit]').click();
  await page.locator('.topbar select').waitFor();
}

function contrast(first, second) {
  const luminance = color => color.match(/\d+/g).slice(0, 3)
    .map(value => Number(value) / 255)
    .map(value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4)
    .reduce((sum, value, i) => sum + value * [0.2126, 0.7152, 0.0722][i], 0);
  const a = luminance(first), b = luminance(second);
  return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

test('文档界面移动布局', async t => {
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined });
  t.after(() => browser.close());
  // 只缩小桌面窗口无法发现缺少 viewport 时浏览器按 980px 缩放的问题。
  const mobile = { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true };
  const page = await browser.newPage(mobile);
  await page.goto(base + '/index.html');
  await page.locator('[name=userName]').waitFor();

  await t.test('登录输入框和提交按钮均有键盘焦点标记', async () => {
    for (const selector of ['[name=userName]', '[name=password]', 'button[type=submit]']) {
      await page.keyboard.press('Tab');
      const visible = await page.locator(selector).evaluate(el => {
        const style = getComputedStyle(el);
        return el.matches(':focus-visible') && style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) > 0;
      });
      assert.ok(visible, selector);
    }
  });

  const colors = await page.evaluate(() => {
    const style = selector => getComputedStyle(document.querySelector(selector));
    return [
      ['登录标题', style('h2').color, style('body').backgroundColor, 3],
      ['登录按钮文字', style('.login_btn').color, style('.login_btn').backgroundColor, 4.5],
      ['输入框边界', style('.login_input').borderColor, style('.main_content').backgroundColor, 3]
    ];
  });
  for (const [label, fg, bg, minimum] of colors) {
    await t.test(label + '对比度', () => {
      const ratio = contrast(fg, bg);
      assert.ok(ratio >= minimum, `${ratio.toFixed(2)} < ${minimum}`);
    });
  }

  await signIn(page, 'test', 'test');
  await t.test('Swagger UI 首页按设备宽度显示', async () => {
    // 两个本地宿主可能使用同名 Cookie，分别建立浏览器上下文。
    const custom = sample ? await browser.newPage(mobile) : page;
    if (sample) {
      await custom.goto(sample + '/index.html');
      await signIn(custom, 'swagger', 'swagger-demo');
      await custom.locator('.swagger-logout').waitFor();
    }
    assert.equal(await custom.evaluate(() => document.documentElement.clientWidth), 390);
    assert.ok(await custom.evaluate(() => document.documentElement.scrollWidth <= 391));
  });

  await page.locator('#bing-ui-navigation').getByRole('link', { name: 'Scalar' }).click();
  await page.locator('.references-layout').first().waitFor();
  await t.test('Scalar 窄屏导航不撑宽页面', async () => {
    await page.setViewportSize({ width: 320, height: 844 });
    await page.locator('body > nav > .authorization-help-trigger').waitFor();
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 320);
  });

  await page.setViewportSize({ width: 390, height: 844 });
  await page.locator('body > nav').getByRole('link', { name: 'Knife4j' }).click();
  const nav = page.locator('.ant-layout-sider-collapsed #knife4j-host-nav');
  await nav.waitFor();
  await page.locator('.content-line-count').first().waitFor();
  await page.evaluate(() => document.fonts.ready);
  // 侧栏先渲染展开宽度再收起，过渡期间的文字测量会误报通过。
  await page.locator('.ant-layout-sider-collapsed').evaluate(async sidebar => {
    await Promise.all(sidebar.getAnimations().map(animation => animation.finished));
  });
  await t.test('Knife4j 首屏搜索框可显示完整提示', async () => {
    const fits = await page.locator('.header .search input').first().evaluate(input => {
      const ctx = document.createElement('canvas').getContext('2d');
      ctx.font = getComputedStyle(input, '::placeholder').font;
      return input.clientWidth >= ctx.measureText(input.placeholder).width;
    });
    assert.ok(fits);
  });
  await t.test('Knife4j 收起侧栏后四个入口的文字不溢出', async () => {
    const entries = nav.locator(':scope > a, :scope > button');
    assert.equal(await entries.count(), 4);
    const heights = await entries.evaluateAll(items => items.map(el => el.getBoundingClientRect().height));
    assert.ok(heights.every(height => height >= 40), '折叠侧栏点击区域高度不足：' + heights);
    const clipped = await entries.evaluateAll(items => items.filter(el => {
      const range = document.createRange();
      range.selectNodeContents(el);
      const text = range.getBoundingClientRect(), box = el.getBoundingClientRect();
      return text.left < box.left - 1 || text.right > box.right + 1 ||
        box.bottom > innerHeight + 1 || !el.contains(document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2));
    }).map(el => el.textContent));
    assert.deepEqual(clipped, []);
  });
  await t.test('Knife4j 首页分组标签和接口统计标签不拆行', async () => {
    const labels = page.locator('.description .content-line h3');
    assert.ok(await labels.count() > 0);
    const wrapped = await labels.evaluateAll(items => items.filter(el =>
      el.offsetHeight > parseFloat(getComputedStyle(el).lineHeight) + 1).map(el => el.textContent));
    assert.deepEqual(wrapped, []);
  });
});
