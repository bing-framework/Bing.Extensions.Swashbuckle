(() => {
  'use strict';
  const data = document.currentScript.dataset;
  const page = data.page || 'swagger';
  const group = new URLSearchParams(location.search).get('group');
  if (page === 'swagger') {
    const nav = document.createElement('nav');
    nav.id = 'bing-ui-navigation';
    nav.setAttribute('aria-label', '文档界面');
    for (const label of ['Knife4j', 'Scalar']) {
      const id = label.toLowerCase();
      if (!(id in data)) continue;
      const link = document.createElement('a');
      link.href = 'resources/' + id + (id === 'knife4j' ? '/index.html' : '/');
      link.textContent = label;
      nav.append(link);
    }
    document.body.prepend(nav);
  }

  // 只在用户切换界面时读取当前分组，不跨标签页存储任何状态。
  document.addEventListener('click', event => {
    const link = event.target.closest('#bing-ui-navigation a, #knife4j-host-nav a, body > nav a');
    if (!link || !['Swagger UI', 'Scalar', 'Knife4j'].includes(link.textContent)) return;
    const selected = document.querySelector(page === 'swagger' ? '.topbar select option:checked'
      : page === 'scalar' ? '.document-selector button' : '.knife4j-logo-data .ant-select-selection-selected-value');
    const url = new URL(link.href);
    const name = selected?.textContent.trim();
    if (name) url.searchParams.set('group', name);
    else url.searchParams.delete('group');
    link.href = url.href;
  }, true);

  // Scalar 在服务端设置默认文档。另两个 UI 的选择器在异步渲染后才可用。
  if (!group || page === 'scalar') return;
  const observer = new MutationObserver(restore);
  observer.observe(document.body, { childList: true, subtree: true });
  const stop = setTimeout(() => observer.disconnect(), 10000);
  let opened = false;
  function restore() {
    if (page === 'swagger') {
      const select = document.querySelector('.topbar select');
      if (!select?.options.length) return;
      const option = Array.from(select.options).find(item => item.text.trim() === group);
      observer.disconnect();
      if (option && !option.selected) {
        select.value = option.value;
        select.dispatchEvent(new Event('change', { bubbles: true }));
      }
    } else {
      const select = document.querySelector('.knife4j-logo-data .ant-select-selection');
      if (!select?.textContent.trim()) return;
      if (select.textContent.trim() !== group) {
        if (!opened) {
          opened = true;
          select.click();
          return;
        }
        const items = document.querySelectorAll('.ant-select-dropdown-menu-item');
        if (!items.length) return;
        const item = Array.from(items).find(item => item.textContent.trim() === group);
        (item || select).click();
      }
      observer.disconnect();
    }
    clearTimeout(stop);
  }
  restore();
})();
