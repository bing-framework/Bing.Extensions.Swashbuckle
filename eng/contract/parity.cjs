'use strict';

// 只忽略样例部署地址和响应说明。保留名为 description 的业务字段及示例数据。
function contract(document) {
  const { servers, host, basePath, schemes, ...result } = structuredClone(document);
  function normalize(schema) {
    if (Array.isArray(schema.required)) schema.required.sort();
    for (const child of Object.values(schema.properties ?? {})) normalize(child);
    if (schema.items) normalize(schema.items);
    for (const key of ['oneOf','allOf','anyOf']) schema[key]?.forEach(normalize);
  }
  function normalizeBody(body) {
    if (body?.schema) normalize(body.schema);
    for (const media of Object.values(body?.content ?? {}))
      if (media.schema) normalize(media.schema);
  }
  for (const schema of Object.values(result.components?.schemas ?? result.definitions ?? {})) normalize(schema);
  for (const item of Object.values(result.paths)) {
    for (const operation of Object.values(item)) {
      normalizeBody(operation.requestBody);
      for (const response of Object.values(operation.responses ?? {})) {
        delete response.description;
        normalizeBody(response);
      }
    }
  }
  return result;
}

module.exports = { contract };
