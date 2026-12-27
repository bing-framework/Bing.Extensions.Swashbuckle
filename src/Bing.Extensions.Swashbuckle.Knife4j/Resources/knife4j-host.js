(function () {
  'use strict';

  // 仅适配 Knife4j 4.5.0：表格单元格把 record 中的联合类型数组渲染成了拼接字符串。
  (function () {
    const app = document.getElementById('app');
    if (!app) return;
    const formatCell = td => {
      if (!td || td.nodeType !== 1 || td.tagName !== 'TD' || !td.closest('.document table')) return;
      const dataIndex = td.__vue__?.column?.dataIndex;
      let key = dataIndex === 'type' || dataIndex === 'schemaValue' ? dataIndex : null;
      if (!dataIndex) {
        const title = td.closest('table').tHead?.rows[0]?.cells[td.cellIndex]?.textContent.trim();
        if (title === '类型' || title === '数据类型') key = 'type';
        else if (title?.toLowerCase() === 'schema') key = 'schemaValue';
      }
      const value = key && td.__vue__?.record?.[key];
      if (!Array.isArray(value) || value.length <= 1) return;
      const span = td.querySelector(':scope > div > span:only-child');
      if (key === 'type' && span && span.textContent === JSON.stringify(value, null, 2)) {
        span.textContent = value.join(' | ');
        return;
      }
      if (td.childNodes.length !== 1 || td.firstChild.nodeType !== 3) return;
      if (td.firstChild.nodeValue !== value.join('')) return;
      td.firstChild.nodeValue = value.join(' | ');
    };
    // OpenAPI 3 解析忽略了 requestBody.content.application/json.example，
    // 直接把原始示例写回 api.requestValue，供原生文档/调试编辑器作为初始内容。
    const applyExample = doc => {
      const api = doc.__vue__?.api;
      const content = api?.originalApiInfo?.requestBody?.content?.['application/json'];
      if (!content) return;
      let example = content.example;
      if (example === undefined && content.examples && typeof content.examples === 'object') {
        for (const key of Object.keys(content.examples)) {
          const entry = content.examples[key];
          if (!entry || typeof entry !== 'object' || Array.isArray(entry)) continue;
          if (entry.externalValue !== undefined || entry.$ref !== undefined) continue;
          if (Object.prototype.hasOwnProperty.call(entry, 'value') && entry.value !== undefined) {
            example = entry.value;
            break;
          }
        }
      }
      if (example === undefined) return;
      const text = JSON.stringify(example, null, 2);
      if (typeof text !== 'string' || api.requestValue === text) return;
      api.requestValue = text;
    };
    const formatProduces = doc => {
      const produces = doc.__vue__?.api?.produces;
      if (!Array.isArray(produces) || produces.length === 0) return;
      const literal = JSON.stringify(produces, null, 2);
      doc.querySelectorAll('.api-basic-title').forEach(title => {
        if (title.textContent.trim() !== '响应数据类型') return;
        const node = title.nextSibling;
        if (!node || node.nodeType !== 3 || node.nodeValue.trim() !== literal) return;
        node.nodeValue = node.nodeValue.replace(literal, produces.join(', '));
      });
    };
    const process = node => {
      if (!node) return;
      if (node.nodeType === 3) {
        formatCell(node.parentNode?.closest?.('td') || node.parentNode);
        return;
      }
      formatCell(node.closest?.('td'));
      node.querySelectorAll?.('.document table td').forEach(formatCell);
      if (node.matches?.('.document')) {
        applyExample(node);
        formatProduces(node);
      }
      node.querySelectorAll?.('.document').forEach(doc => {
        applyExample(doc);
        formatProduces(doc);
      });
    };
    process(app);
    new MutationObserver(mutations => mutations.forEach(mutation => {
      if (mutation.type === 'characterData') formatCell(mutation.target.parentNode?.closest?.('td') || mutation.target.parentNode);
      else {
        formatCell(mutation.target.closest?.('td'));
        mutation.addedNodes.forEach(process);
      }
    })).observe(app, { childList: true, subtree: true, characterData: true });
  })();

  var data = document.currentScript.dataset;
  var nav = document.createElement('nav');
  nav.id = 'knife4j-host-nav';
  nav.setAttribute('aria-label', '文档导航');

  function add(label, href) {
    if (!href) return;
    var link = document.createElement('a');
    link.href = href;
    link.textContent = label;
    nav.appendChild(link);
  }

  function addAuthorizationHelp() {
    var template = document.getElementById('authorization-help');
    if (!template || !template.content) return;
    nav.appendChild(template.content.cloneNode(true));
  }

  add('Swagger UI', data.swaggerUi);
  add('Scalar', data.scalar);
  if (data.logout) addAuthorizationHelp();
  add('退出文档', data.logout);
  if (!nav.firstChild) return;

  var attempts = 200;
  function build() {
    if (document.getElementById('knife4j-host-nav')) return true;
    var host = document.querySelector('.ant-layout-sider-children');
    if (!host || !host.querySelector('.knife4j-menu')) return false;
    host.appendChild(nav);
    document.documentElement.classList.add('knife4j-host-ready');
    return true;
  }

  if (build()) return;
  var timer = setInterval(function () {
    if (build() || --attempts <= 0) clearInterval(timer);
  }, 50);
})();
