'use strict';
const assert = require('node:assert/strict');
const path = require('node:path');

module.exports = async function verifyAuthorizationHelp(page, { nav, out, operation }) {
  const helpButton = nav.getByRole('button', { name: '授权说明', exact: true }).first();
  await helpButton.waitFor({ state: 'visible' });
  assert.equal(await helpButton.evaluate(el => el.tagName), 'BUTTON',
    '授权说明 must be a native button');

  let requestsDuringHelp = 0;
  const onRequest = () => { requestsDuringHelp++; };
  page.on('request', onRequest);
  const dialog = page.locator('dialog.authorization-help-dialog').first();
  try {
    await dialog.waitFor({ state: 'attached' });
    assert.equal(await dialog.isVisible(), false, '授权说明 dialog must be hidden before opening');
    assert.equal(await dialog.evaluate(el => getComputedStyle(el).display), 'none',
      'Closed 授权说明 dialog must not intercept pointer events');
    await helpButton.click();
    await dialog.waitFor({ state: 'visible' });
    const info = await dialog.evaluate(el => {
      const rect = el.getBoundingClientRect();
      return {
        tag: el.tagName,
        open: el.open,
        modal: el.matches(':modal'),
        text: el.innerText,
        inputs: el.querySelectorAll('input, textarea, select, [contenteditable]:not([contenteditable="false"])').length,
        centerX: (rect.left + rect.right) / 2,
        centerY: (rect.top + rect.bottom) / 2,
        viewportWidth: window.innerWidth,
        viewportHeight: window.innerHeight
      };
    });
    assert.equal(info.tag, 'DIALOG', '授权说明 must open a native dialog');
    assert.equal(info.open, true, '授权说明 dialog must be open');
    assert.equal(info.modal, true, '授权说明 dialog must be modal');
    assert.ok(Math.abs(info.centerX - info.viewportWidth / 2) <= 1.5,
      `授权说明 dialog must be horizontally centered in the viewport (${JSON.stringify(info)})`);
    assert.ok(Math.abs(info.centerY - info.viewportHeight / 2) <= 1.5,
      `授权说明 dialog must be vertically centered in the viewport (${JSON.stringify(info)})`);
    assert.equal(info.inputs, 0, '授权说明 dialog must not contain input controls');
    assert.ok(info.text.includes('文档登录'), '授权说明 must explain 文档登录');
    assert.ok(info.text.includes('接口授权'), '授权说明 must explain 接口授权');
    assert.match(info.text, operation, '授权说明 must describe this UI operation');
    await page.screenshot({ path: path.join(out, 'auth-help.png'), fullPage: false });
    await page.keyboard.press('Tab');
    assert.equal(await dialog.evaluate(el => el.contains(document.activeElement)), true,
      'Tab must keep focus inside 授权说明 dialog');
    await page.keyboard.press('Escape');
    await dialog.waitFor({ state: 'hidden' });
    assert.equal(await dialog.evaluate(el => getComputedStyle(el).display), 'none',
      'Closed 授权说明 dialog must be hidden after Esc');
    assert.equal(await helpButton.evaluate(el => document.activeElement === el), true,
      'Esc must close 授权说明 and return focus to its button');

    await helpButton.click();
    await dialog.waitFor({ state: 'visible' });
    assert.equal(await dialog.evaluate(el => el.matches(':modal')), true,
      'Reopened 授权说明 dialog must be modal');
    const closeButton = dialog.getByRole('button', { name: '关闭', exact: true }).first();
    await closeButton.waitFor({ state: 'visible' });
    await closeButton.click();
    await dialog.waitFor({ state: 'hidden' });
    assert.equal(await dialog.evaluate(el => getComputedStyle(el).display), 'none',
      'Closed 授权说明 dialog must be hidden after clicking 关闭');
    assert.equal(await helpButton.evaluate(el => document.activeElement === el), true,
      'Clicking 关闭 must close 授权说明 and return focus to its button');
  } finally {
    page.off('request', onRequest);
  }
  assert.equal(requestsDuringHelp, 0, '授权说明 must not send extra network requests');
  return helpButton;
};
