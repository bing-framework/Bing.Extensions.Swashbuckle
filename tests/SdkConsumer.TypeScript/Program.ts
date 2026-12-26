import assert from "node:assert/strict";
import { mkdir, writeFile } from "node:fs/promises";
import { dirname } from "node:path";
import { ApiClient as DemoV1Client, ApiException as DemoV1Exception, DemoState, SdkError } from "../../artifacts/sdk/typescript/Demov1";
import { ApiClient as DemoV2Client } from "../../artifacts/sdk/typescript/Demov2";
import {
  ApiClient as MinimalV1Client,
  DemoRequest as MinimalV1Request,
  DemoState as MinimalV1State,
  FileParameter as MinimalV1File
} from "../../artifacts/sdk/typescript/Minimalv1";
import { ApiClient as MinimalV2Client } from "../../artifacts/sdk/typescript/Minimalv2";

type FetchCredentials = { bearer?: string };
type ScenarioResult = { name: string; passed: boolean; detail?: string };
type SdkHttpError = Error & { status: number; response: string; result: unknown };

function isSdkHttpError(value: unknown): value is SdkHttpError {
  return value instanceof Error && "status" in value && "response" in value && "result" in value;
}

function createFetch(credentials: FetchCredentials, onRequest?: (url: string) => void): typeof fetch {
  return async (input, init) => {
    const headers = new Headers(input instanceof Request ? input.headers : undefined);
    new Headers(init?.headers).forEach((value, key) => headers.set(key, value));
    if (credentials.bearer) headers.set("Authorization", `Bearer ${credentials.bearer}`);
    headers.set("X-Swagger-Demo", "typescript-sdk-consumer");
    onRequest?.(input instanceof Request ? input.url : String(input));

    return globalThis.fetch(input, { ...init, headers });
  };
}

function fileParameter(fileName: string, contents: string): MinimalV1File {
  return { data: new File([contents], fileName, { type: "text/plain" }), fileName };
}

async function expectHttpError(action: () => Promise<unknown>, expectedStatus: number): Promise<SdkHttpError> {
  let caught: unknown;
  try {
    await action();
  } catch (error) {
    caught = error;
  }

  assert.ok(isSdkHttpError(caught), `Expected the generated SDK to throw an HTTP ${expectedStatus} error`);
  assert.equal(caught.status, expectedStatus);
  return caught;
}

function isSdkError(value: unknown): value is SdkError {
  return typeof value === "object" && value !== null
    && "code" in value && typeof value.code === "string"
    && "message" in value && typeof value.message === "string";
}

async function writeReport(path: string | undefined, report: unknown): Promise<void> {
  if (!path) return;
  await mkdir(dirname(path), { recursive: true });
  await writeFile(path, `${JSON.stringify(report, null, 2)}\n`, "utf8");
}

async function main(): Promise<void> {
  const baseUrl = process.argv[2];
  const resultPath = process.argv[3];
  assert.ok(baseUrl, "Usage: Program.js <base-url> [result-path]");
  assert.equal(DemoState.Disabled, -1, "The generated enum must preserve its negative value");
  assert.equal(DemoState.Ready, 1, "The generated enum must preserve its declared value");

  const results: ScenarioResult[] = [];
  const run = async (name: string, action: () => Promise<void>): Promise<void> => {
    try {
      await action();
      results.push({ name, passed: true });
    } catch (error) {
      results.push({ name, passed: false, detail: error instanceof Error ? error.message : String(error) });
      throw error;
    }
  };

  const http = { fetch: createFetch({ bearer: "demo-bearer" }) };
  const demoV1 = new DemoV1Client(baseUrl, http);
  const demoV1NoBearer = new DemoV1Client(baseUrl, { fetch: createFetch({}) });
  const demoV1NoQueryKey = new DemoV1Client(baseUrl, http);
  const demoV2 = new DemoV2Client(baseUrl, http);
  const minimalV1 = new MinimalV1Client(baseUrl, http);
  const minimalV2Requests: string[] = [];
  const minimalV2 = new MinimalV2Client(baseUrl, {
    fetch: createFetch({ bearer: "demo-bearer" }, url => minimalV2Requests.push(url))
  });

  try {
    await run("demo-create-item-negative-enum", async () => {
      const item = await demoV1.demoCreateItem({ name: "typescript-sdk-item", state: DemoState.Disabled });
      assert.equal(item.state, DemoState.Disabled);
      assert.equal(item.name, "typescript-sdk-item");
    });

    await run("sdk-list-pagination-nullability", async () => {
      const page = await demoV1.sdkListItems(1, 10);
      assert.equal(page.page, 1);
      assert.equal(page.pageSize, 10);
      assert.equal(page.nextPage, null);
      assert.ok(page.items.length > 0);
      assert.ok(page.items.some(item => item.note === null));
    });

    await run("sdk-get-item-nullable-note", async () => {
      const item = await demoV1.sdkGetItem(1);
      assert.equal(item.id, 1);
      assert.equal(item.note, null);
    });

    await run("sdk-get-item-structured-404", async () => {
      const error = await expectHttpError(() => demoV1.sdkGetItem(-2147483648), 404);
      assert.ok(error instanceof DemoV1Exception);
      assert.ok(isSdkError(error.result));
      assert.equal(error.result.code, "item_not_found");
      assert.deepEqual(JSON.parse(error.response), error.result);
      assert.match(error.headers["content-type"], /json/);
    });

    await run("sdk-list-validation-400", async () => {
      const error = await expectHttpError(() => demoV1.sdkListItems(0, 3), 400);
      assert.ok(error instanceof DemoV1Exception);
      assert.ok(error.result.errors.page.length > 0);
      assert.deepEqual(JSON.parse(error.response), error.result);
    });

    await run("sdk-list-unauthorized-401", async () => {
      const error = await expectHttpError(() => demoV1NoBearer.sdkListItems(1, 10), 401);
      assert.ok(DemoV1Exception.isApiException(error));
    });

    await run("echo-bearer-query-key-custom-header", async () => {
      const echo = await demoV1.demoEcho("demo-query-key");
      assert.equal(echo.authorization, "Bearer demo-bearer");
      assert.equal(echo.apiKey, "demo-query-key");
      assert.equal(echo.customHeader, "typescript-sdk-consumer");
    });

    await run("echo-rejects-missing-query-key", async () => {
      await expectHttpError(() => demoV1NoQueryKey.demoEcho(), 403);
    });

    await run("echo-rejects-missing-bearer", async () => {
      await expectHttpError(() => demoV1NoBearer.demoEcho("demo-query-key"), 403);
    });

    await run("demo-upload-file-and-note", async () => {
      const file = fileParameter("sdk-note.txt", "typescript-sdk-upload");
      const response = await demoV1.demoUpload(file, "upload note");
      assert.equal(response.fileName, "sdk-note.txt");
      assert.equal(response.length, "typescript-sdk-upload".length);
      assert.equal(response.note, "upload note");
    });

    await run("demo-upload-file-without-note", async () => {
      const file = fileParameter("sdk-no-note.txt", "typescript-sdk-file-only");
      const response = await demoV1.demoUpload(file, undefined);
      assert.equal(response.fileName, "sdk-no-note.txt");
      assert.equal(response.length, "typescript-sdk-file-only".length);
      assert.equal(response.note, null);
    });

    await run("demo-upload-note-without-file", async () => {
      const response = await demoV1.demoUpload(undefined, "note without file");
      assert.equal(response.fileName, null);
      assert.equal(response.note, "note without file");
    });

    await run("minimal-v1-item", async () => {
      const item = await minimalV1.getMinimalItemV1(1);
      assert.equal(item.id, 1);
      assert.equal(item.name, "v1 商品");
    });

    await run("minimal-v1-create-typed-dto", async () => {
      const request: MinimalV1Request = { name: "typescript minimal dto", state: MinimalV1State.Ready };
      const item = await minimalV1.createMinimalItem(request);
      assert.equal(item.name, request.name);
      assert.equal(item.state, request.state);
    });

    await run("minimal-v1-upload", async () => {
      const file = fileParameter("minimal.txt", "minimal typescript upload");
      const response = await minimalV1.uploadMinimalFile(file, "minimal note");
      assert.equal(response.fileName, "minimal.txt");
      assert.equal(response.note, "minimal note");
    });

    await run("minimal-v1-note-without-file", async () => {
      const response = await minimalV1.uploadMinimalFile(undefined, "minimal note without file");
      assert.equal(response.fileName, null);
      assert.equal(response.note, "minimal note without file");
    });

    await run("minimal-v2-item", async () => {
      const item = await minimalV2.getMinimalItemV2(1);
      assert.equal(item.id, 1);
      assert.equal(item.name, "v2 商品");
      assert.ok(minimalV2Requests.some(url => new URL(url).pathname === "/api/v2/minimal/items/1"));
    });

    await run("demo-v2-sdk-client", async () => {
      const item = await demoV2.demoCreateItem({ name: "typescript-sdk-v2-item", state: 1 });
      assert.equal(item.name, "typescript-sdk-v2-item");
    });

    const report = {
      marker: "SDK_TYPESCRIPT_PASS",
      status: "passed",
      runtime: process.version,
      baseUrl,
      results,
      count: results.length
    };
    await writeReport(resultPath, report);
    process.stdout.write(`${JSON.stringify(report)}\n`);
  } catch (error) {
    const report = {
      marker: "SDK_TYPESCRIPT_FAIL",
      status: "failed",
      runtime: process.version,
      baseUrl,
      results,
      failure: error instanceof Error ? error.message : String(error)
    };
    await writeReport(resultPath, report);
    process.stderr.write(`${JSON.stringify(report)}\n`);
    process.stderr.write(`${error instanceof Error ? error.stack : String(error)}\n`);
    process.exitCode = 1;
  }
}

void main().catch((error: unknown) => {
  process.stderr.write(`${error instanceof Error ? error.stack : String(error)}\n`);
  process.exitCode = 1;
});
