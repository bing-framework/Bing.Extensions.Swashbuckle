import { strict as assert } from "node:assert";
import {
  ApiClient, ApiException, QuotaProblem, VersionProblem
} from "../../artifacts/native-openapi/sdk-values/typescript/Errors31";

async function verify(): Promise<void> {
  const client = new ApiClient(process.argv[2], { fetch });
  await client.checkDelivery("ok");

  async function error(kind: string, status: number, raw: string): Promise<ApiException> {
    try {
      await client.checkDelivery(kind);
    } catch (caught) {
      assert.ok(caught instanceof ApiException, kind);
      assert.equal(caught.status, status);
      assert.equal(caught.headers["x-trace-id"], "trace-" + kind);
      assert.equal(caught.response, raw);
      return caught;
    }
    assert.fail("Expected HTTP " + status + " for " + kind);
  }

  const missing = await error("missing", 404, '{ "title": "找不到记录", "status": 410, "traceId": "abc" }');
  assert.equal(missing.result.status, 410);
  assert.equal(missing.result.title, "找不到记录");
  const validation = await error("validation", 400, '{"title":"Invalid","errors":{"page":["min","max"]}}');
  assert.deepEqual(validation.result.errors.page, ["min", "max"]);
  const quota = await error("limit", 409, '{"remaining":7,"kind":"limit"}');
  assert.ok(quota.result instanceof QuotaProblem);
  assert.equal(quota.result.remaining, 7);
  const version = await error("version", 409, '{"kind":"version","expected":"v2"}');
  assert.ok(version.result instanceof VersionProblem);
  assert.equal(version.result.expected, "v2");
  for (const failure of [
    await error("empty", 404, ""),
    await error("proxy", 404, '{"title":"proxy"}'),
    await error("offline", 503, "temporarily unavailable")
  ]) {
    assert.equal(failure.result, undefined);
    assert.equal(failure.cause, undefined);
  }
  const unknown = await error("unknown", 409, '{"kind":"future","detail":"retry"}');
  assert.equal(unknown.result, undefined);
  assert.ok(unknown.cause instanceof TypeError);
  const malformed = await error("malformed", 404, "{");
  assert.equal(malformed.result, undefined);
  assert.ok(malformed.cause instanceof SyntaxError);
}

verify().catch(error => { console.error(error); process.exitCode = 1; });
