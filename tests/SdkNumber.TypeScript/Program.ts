import { NumberClient, ExactPayload, PrecisionError, ApiException } from "__GENERATED_CLIENT__";
import { createNumberFetch, FetchLike, NumberPlan, NumberWireError, rewriteJson } from "__NUMBER_WIRE__";

declare const process: { argv: string[]; exitCode: number };
declare function require(name: string): { readFileSync(path: string, encoding: string): string };
const fs = require("node:fs");
const plan = JSON.parse(fs.readFileSync(process.argv[3], "utf-8")) as NumberPlan;
interface Vectors {
  equivalents: { kind: string; text: string; expected: string }[];
  invalidNumbers: { kind: string; text: string }[];
  requestRejections: { field: string; token: string; name: string }[];
  responseRejections: string[];
}
const vectors = JSON.parse(fs.readFileSync(process.argv[4], "utf-8")) as Vectors;
type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
const scalarTypes: Equal<ExactPayload["signed" | "unsigned" | "amount" | "kind"], string> = true;
const arrayType: Equal<ExactPayload["signedValues"][number], string> = true;
const dictionaryType: Equal<ExactPayload["amountsByKey"][string], string> = true;
const nullableType: Equal<ExactPayload["nullableSigned"], string | null | undefined> = true;
const errorType: Equal<PrecisionError["code"], string> = true;
const signedValues = ["9007199254740990", "9007199254740991", "9007199254740992", "9007199254740993", "-9007199254740990", "-9007199254740991", "-9007199254740992", "-9007199254740993", "-9223372036854775808", "9223372036854775807"];
const cases: string[] = [];
const exchanges: { request: string; response: string; status: number; numberWireHeader: string | null; path: string; pathId: string | null; pathRoute: string | null }[] = [];
const payloadPointer = "/components/schemas/ExactPayload";
function check(value: unknown, message: string): asserts value { if (!value) throw new Error(message); }
function pointer(kind: string): string { return payloadPointer + "/properties/" + (kind === "int64" ? "signed" : kind === "uint64" ? "unsigned" : "amount"); }
function reject(action: () => unknown, name: string): void {
  let rejected = false;
  try { action(); } catch (error) { if (!(error instanceof NumberWireError)) throw error; rejected = true; }
  check(rejected, "Expected NumberWireError: " + name); cases.push(name);
}
async function rejectAsync(action: () => Promise<unknown>, name: string): Promise<void> {
  let rejected = false;
  try { await action(); } catch (error) { if (!(error instanceof NumberWireError)) throw error; rejected = true; }
  check(rejected, "Expected NumberWireError: " + name); cases.push(name);
}
function payload(signed: string, nullableSigned: string | null): ExactPayload {
  return {
    signed, unsigned: "18446744073709551615", amount: "12345678901234567890123456.78", kind: signed.startsWith("-") ? "-9223372036854775808" : "9223372036854775807",
    nullableSigned, signedValues, constrainedAmount: "0.2", forceError: false,
    amountsByKey: { fraction: "-12345678901234567890123456.78", max: "79228162514264337593543950335", min: "-79228162514264337593543950335", tiny: "0.0000000000000000000000000001", "精确金额😀": "0.1", 'a"b\\c': "1" },
    shared: { signed: "9223372036854775807", label: "shared" }, otherShared: { signed: "-9223372036854775808", label: "other" }, label: "ordinary 9007199254740993\n中文😀", ratio: 1.25
  };
}
function checkPayload(value: ExactPayload, expected: ExactPayload): void {
  for (const key of ["signed", "unsigned", "amount", "kind", "constrainedAmount"] as const)
    check(typeof value[key] === "string" && value[key] === expected[key], "Exact field changed: " + key + "; got " + value[key]);
  check(value.nullableSigned === expected.nullableSigned, "Nullable leaf changed");
  check(value.signedValues.length === expected.signedValues.length && value.signedValues.every((entry, index) => typeof entry === "string" && entry === expected.signedValues[index]), "Array changed");
  check(Object.keys(value.amountsByKey).length === Object.keys(expected.amountsByKey).length, "Dictionary count");
  for (const [key, text] of Object.entries(expected.amountsByKey)) check(typeof value.amountsByKey[key] === "string" && value.amountsByKey[key] === text, "Dictionary leaf changed: " + key);
  check(typeof value.shared?.signed === "string" && value.shared.signed === expected.shared?.signed && value.otherShared?.signed === expected.otherShared?.signed, "Shared reference leaves changed");
  check(value.label === expected.label && value.ratio === expected.ratio, "Ordinary fields changed");
}
function checkWire(exchange: typeof exchanges[number], expected: ExactPayload): void {
  check(exchange.status === 200 && exchange.numberWireHeader === "native-number", "Wire status/business header");
  // Raw wire number tokens reach the schema-aware lexer before JSON.parse; the
  // rewriter rejects selected string tokens and we compare its strings to golden text.
  checkPayload(JSON.parse(rewriteJson(exchange.request, plan, payloadPointer, "response")) as ExactPayload, expected);
  checkPayload(JSON.parse(rewriteJson(exchange.response, plan, payloadPointer, "response")) as ExactPayload, expected);
}
async function codec(): Promise<void> {
  const directional = "/components/schemas/DirectionalPayload";
  check(rewriteJson('{"requestOnly":"9223372036854775807","responseOnly":null}', plan, directional, "request") === '{"requestOnly":9223372036854775807}', "Request must omit readOnly");
  cases.push("directional-readonly-request-omission");
  check(rewriteJson('{"responseOnly":18446744073709551615,"requestOnly":null}', plan, directional, "response") === '{"responseOnly":"18446744073709551615"}', "Response must omit writeOnly");
  cases.push("directional-writeonly-response-omission");
  reject(() => rewriteJson("{}", plan, directional, "request"), "directional-request-required");
  reject(() => rewriteJson("{}", plan, directional, "response"), "directional-response-required");
  for (const vector of vectors.equivalents) {
    check(rewriteJson(JSON.stringify(vector.text), plan, pointer(vector.kind), "request") === vector.expected, "Request equivalence: " + vector.text);
    check(JSON.parse(rewriteJson(vector.text, plan, pointer(vector.kind), "response")) === vector.expected, "Response equivalence: " + vector.text);
    cases.push("bidirectional-equivalence:" + vector.text);
  }
  for (const vector of vectors.invalidNumbers) reject(() => rewriteJson(JSON.stringify(vector.text), plan, pointer(vector.kind), "request"), "invalid-sdk-numeric-text:" + vector.text.replace("\n", "\\n"));
  for (const raw of ['{"x":1,"\\u0078":2}', '{"x":"\\q"}', "{} false", "01", "NaN", "[1,]", '{"x":1,}', '"unterminated', "1e9999999999999999999999"])
    reject(() => rewriteJson(raw, plan, "/ordinary", "response"), "invalid-json:" + raw);
  reject(() => rewriteJson("[" + "1".repeat(257) + "]", plan, "/ordinary", "response"), "number-token-character-budget");
  reject(() => rewriteJson("[".repeat(66) + "0" + "]".repeat(66), plan, "/ordinary", "response"), "json-depth-budget");
  reject(() => rewriteJson('"' + "x".repeat(1048576) + '"', plan, "/ordinary", "response"), "json-input-byte-budget");
  let small = JSON.parse(JSON.stringify(plan)) as NumberPlan; small.budgets.maxTokens = 4;
  reject(() => rewriteJson("[0,0,0,0]", small, "/ordinary", "response"), "json-token-budget");
  small = JSON.parse(JSON.stringify(plan)) as NumberPlan; small.budgets.maxBodyBytes = 64;
  small.schemas["/expansion"] = { type: "array", nullable: false, items: pointer("decimal") };
  reject(() => rewriteJson("[1e-28,1e-28,1e-28]", small, "/expansion", "response"), "json-output-byte-budget");
  small = JSON.parse(JSON.stringify(plan)) as NumberPlan; small.budgets.maxExponent = 257;
  reject(() => rewriteJson("0", small, "/ordinary", "response"), "plan-cannot-raise-runtime-ceiling");
  reject(() => rewriteJson("1", plan, pointer("int64"), "request"), "selected-request-rejects-number-token");
  reject(() => rewriteJson('"1"', plan, pointer("int64"), "response"), "selected-response-rejects-string-token");
  check(rewriteJson("null", plan, payloadPointer + "/properties/nullableSigned", "request") === "null", "Nullable leaf"); cases.push("nullable-leaf");
  const ordinary = '{"signed":9007199254740993,"other":1.234567890123456789e200,"label":"9007199254740993\\n中文😀"}';
  check(rewriteJson(ordinary, plan, "/ordinary", "response") === ordinary, "Unselected token semantics"); cases.push("unselected-raw-number-and-unicode");
  const escaped = rewriteJson('{"\\u0073igned":9223372036854775807}', plan, "/components/schemas/SharedNumeric", "response");
  check(JSON.parse(escaped).signed === "9223372036854775807", "Escaped property name"); cases.push("escaped-property-name");
  const dictionary = JSON.parse(rewriteJson('{"精确金额😀":1e-28,"a\\\"b\\\\c":0.1}', plan, payloadPointer + "/properties/amountsByKey", "response")) as Record<string, string>;
  check(dictionary["精确金额😀"] === "0.0000000000000000000000000001" && dictionary['a"b\\c'] === "0.1", "Unicode dictionary"); cases.push("unicode-and-escaped-dictionary-keys");
  const enumPlan = JSON.parse(JSON.stringify(plan)) as NumberPlan;
  enumPlan.schemas["/enum"] = { kind: "int64", nullable: true, enum: ["0", null] };
  check(rewriteJson("null", enumPlan, "/enum", "response") === "null", "Nullable enum null"); cases.push("nullable-enum-explicit-null");
  reject(() => rewriteJson("1", enumPlan, "/enum", "response"), "nullable-enum-rejects-outside-set");
  enumPlan.schemas["/enum"].enum = ["0"];
  reject(() => rewriteJson("null", enumPlan, "/enum", "response"), "nullable-enum-requires-null-member");
  await transport();
  await pathTransport();
}
async function pathTransport(): Promise<void> {
  const directional = "/components/schemas/DirectionalPayload";
  const route = (path: string, method = "POST", pathParameters?: string[]) => ({ method, path, pathParameters, requestSchema: method === "POST" ? directional : null, requestRequired: true, responses: { "200": directional } });
  const withRoutes = (operations: unknown[]): NumberPlan => ({ ...plan, operations: operations as NumberPlan["operations"] });
  const template = route("/dispatch/{id}", "POST", ["id"]);
  const staticRoute = { ...route("/dispatch/static"), requestSchema: null };
  const dottedStaticRoute = { ...route("/dispatch/static.v1"), requestSchema: null };
  // Put the template first so a list-order implementation cannot satisfy static priority.
  const routed = withRoutes([template, route("/dispatch/{id}", "GET", ["id"]), staticRoute, dottedStaticRoute, route("/literal/a.b", "GET")]);
  let requests = 0;
  const adapted = createNumberFetch(routed, async (_, init) => {
    requests++;
    if (init?.body != null) check(init.body === '{"requestOnly":9223372036854775807}', "Template request numeric wire");
    return new Response('{"responseOnly":18446744073709551615}', { headers: { "Content-Type": "application/json" } });
  });
  const options: RequestInit = { method: "POST", headers: { "Content-Type": "application/json" }, body: '{"requestOnly":"9223372036854775807"}' };
  for (const id of ["42", "slug_Ab-~9", "release.v1", "a..b", ".leading", "trailing.", "..."]) {
    const response = await adapted("http://number.test/dispatch/" + id + "?ordinary=query", options);
    check(await response.text() === '{"responseOnly":"18446744073709551615"}', "Template response numeric adaptation");
    cases.push("path-template-safe-segment:" + id);
  }
  check(await (await adapted("http://number.test/dispatch/static", { method: "POST" })).text() === '{"responseOnly":"18446744073709551615"}', "Static route selected before template");
  cases.push("path-static-priority-before-template");
  check(await (await adapted("http://number.test/dispatch/static.v1", { method: "POST" })).text() === '{"responseOnly":"18446744073709551615"}', "Dotted static route selected before template");
  cases.push("path-dotted-static-priority-before-template");
  await adapted("http://number.test/dispatch/read", { method: "GET" });
  await adapted("http://number.test/literal/a.b", { method: "GET" });
  cases.push("path-method-dispatch-and-legacy-static-plan");
  // URL and Request may erase dot segments before the adapter sees the input.
  const normalized = new URL("http://number.test/dispatch/ignored/../release.v1");
  check(normalized.pathname === "/dispatch/release.v1", "Characterize pre-normalized observable URL");
  await adapted(normalized, { method: "GET" });
  cases.push("path-pre-normalized-url-observable-dotted-value");
  await adapted(new Request("http://number.test/dispatch/./release.v1"));
  cases.push("path-pre-normalized-request-observable-dotted-value");
  const before = requests;
  for (const suffix of ["", ".", "..", "%61", "%2F", "%2e%2e", "a%2Eb", "a%252Eb", "bad value", "中文", "a/b", "a\\b", "a/../good", "a/./good", "good#fragment", "go\nod", "go\tod"])
    await rejectAsync(() => adapted("http://number.test/dispatch/" + suffix, options), "path-unsafe-or-missing-segment:" + suffix.replace(/\s/g, "_"));
  await rejectAsync(() => adapted("http://number.test/prefix/dispatch/id", options), "path-template-full-path-required");
  await rejectAsync(() => adapted("http://number.test/dispatch/id", { ...options, method: "DELETE" }), "path-template-method-required");
  await rejectAsync(() => adapted("http://number.test/dispatch/release.v1", { ...options, method: "DELETE" }), "path-dotted-template-method-required");
  await rejectAsync(() => adapted("http://number.test/dispatch/static", { method: "GET" }), "path-static-method-miss-must-not-fall-through");
  await rejectAsync(() => adapted("http://number.test/dispatch/static.v1", { method: "GET" }), "path-dotted-static-method-miss-must-not-fall-through");
  check(requests === before, "Rejected path reached transport"); cases.push("path-invalid-input-request-count-zero");
  for (const [left, right] of [
    [route("/dispatch/{id}", "POST", ["id"]), route("/dispatch/{slug}", "POST", ["slug"])],
    [route("/{entity}/me", "POST", ["entity"]), route("/books/{id}", "POST", ["id"])],
    [route("/dispatch/{id}", "POST", ["id"]), route("/dispatch/{slug}", "GET", ["slug"])]
  ]) reject(() => createNumberFetch(withRoutes([left, right])), "path-plan-rejects-overlapping-or-renamed-template");
  for (const literal of ["ending.a", "a..b", ".leading", "trailing.", "..."])
    reject(() => createNumberFetch(withRoutes([route("/{entity}/" + literal, "POST", ["entity"]), route("/fixed/{id}", "POST", ["id"])])), "path-plan-rejects-dotted-template-overlap:" + literal);
  for (const invalid of [route("/dispatch/{id}"), route("/dispatch/{id}", "POST", ["other"]), route("/dispatch/{id}", "POST", ["id", "id"]),
    route("/dispatch/prefix-{id}", "POST", ["id"]), route("/dispatch/{id}/{id}", "POST", ["id"]), route("/dispatch/%61", "POST"),
    route("/dispatch/static", "POST", ["id"]), route("/dispatch/{id}", "POST", [])])
    reject(() => createNumberFetch(withRoutes([invalid])), "path-plan-rejects-invalid-template-metadata-or-literal");
  createNumberFetch(withRoutes([route("/{entity}/me", "GET", ["entity"]), route("/books/{id}", "POST", ["id"])]));
  createNumberFetch(withRoutes([route("/{entity}/ending;a", "POST", ["entity"]), route("/books/{id}", "POST", ["id"])]));
  createNumberFetch(withRoutes([route("/{entity}/ending.a", "GET", ["entity"]), route("/books/{id}", "POST", ["id"])]));
  cases.push("path-plan-allows-method-and-segment-disjoint-templates");
}
async function transport(): Promise<void> {
  const sdk = JSON.stringify(payload("9007199254740993", null));
  const wire = rewriteJson(sdk, plan, payloadPointer, "request");
  const options: RequestInit = { method: "POST", headers: { "Content-Type": "application/json; charset=\"UTF-8\"", "Content-Length": "999999", "Content-Encoding": "gzip", "X-Business": "request" }, body: sdk };
  const adapted = createNumberFetch(plan, async (_, init) => {
    const headers = new Headers(init?.headers);
    check(headers.get("content-length") === null && headers.get("content-encoding") === null && headers.get("X-Business") === "request", "Stale request headers");
    check(String(init?.body) === wire, "Request not rewritten");
    return new Response(wire, { status: 200, statusText: "Precise", headers: { "Content-Type": "application/json; charset=UTF-8", "Content-Length": "999999", "Content-Encoding": "gzip", "X-Business": "response" } });
  });
  const response = await adapted("http://number.test/v1/number/echo", options);
  check(response.status === 200 && response.statusText === "Precise" && response.headers.get("X-Business") === "response", "Response status/business header");
  check(!response.headers.has("content-length") && !response.headers.has("content-encoding"), "Stale response headers");
  checkPayload(JSON.parse(await response.text()) as ExactPayload, payload("9007199254740993", null)); cases.push("transport-headers-status-and-release");
  for (const type of ["text/plain", "application/json; charset=latin1"]) {
    let requests = 0;
    const inner: FetchLike = async () => { requests++; return new Response(wire, { headers: { "Content-Type": "application/json" } }); };
    await rejectAsync(() => createNumberFetch(plan, inner)("http://number.test/v1/number/echo", { ...options, headers: { "Content-Type": type } }), "request-media:" + type);
    check(requests === 0, "Invalid request reached transport");
    let released = false;
    const body = new ReadableStream<Uint8Array>({ cancel() { released = true; } });
    const invalidResponse = new Response(body, { headers: { "Content-Type": type } });
    await rejectAsync(() => createNumberFetch(plan, async () => invalidResponse)("http://number.test/v1/number/echo", options), "response-media:" + type);
    check(released, "Invalid response stream was not canceled");
  }
  await rejectAsync(() => createNumberFetch(plan, async () => new Response(new Uint8Array([255]), { headers: { "Content-Type": "application/json" } }))("http://number.test/v1/number/echo", options), "response-invalid-utf8");
  let oversizedReleased = false;
  const oversized = new ReadableStream<Uint8Array>({ start(controller) { controller.enqueue(new Uint8Array(1048577)); }, cancel() { oversizedReleased = true; } });
  await rejectAsync(() => createNumberFetch(plan, async () => new Response(oversized, { headers: { "Content-Type": "application/json" } }))("http://number.test/v1/number/echo", options), "response-stream-without-length-byte-budget");
  check(oversizedReleased, "Oversized response stream not canceled");
  let unmatchedRequests = 0;
  const unmatched = createNumberFetch(plan, async (_, init) => { check(init?.body === "1", "Unmatched request rewritten"); unmatchedRequests++; return new Response("raw", { status: 502 }); });
  for (const path of ["/v1/number/echo-more", "/prefix/v1/number/echo"]) await rejectAsync(() => unmatched("http://number.test" + path, { method: "POST", body: "1" }), "unplanned-full-path:" + path);
  await rejectAsync(() => unmatched("http://number.test/v1/number/echo", { method: "GET", body: "1" }), "unplanned-method");
  check(unmatchedRequests === 0, "Unplanned method/path reached transport"); cases.push("dispatch-requires-full-path-and-method");
  const unselected = JSON.parse(JSON.stringify(plan)) as NumberPlan;
  unselected.operations.push({ method: "POST", path: "/unselected", requestSchema: null, responses: { "502": null } });
  const plain = await createNumberFetch(unselected, async (_, init) => { check(init?.body === "1", "Explicit unselected request changed"); return new Response("raw", { status: 502 }); })("http://number.test/unselected", { method: "POST", body: "1" });
  check(await plain.text() === "raw", "Explicit unselected response changed"); cases.push("explicitly-planned-unselected-operation");
  const defaultPlan = JSON.parse(JSON.stringify(plan)) as NumberPlan; defaultPlan.operations.find(item => item.path === "/v1/number/echo")!.responses.default = "/components/schemas/PrecisionError";
  const fallback = await createNumberFetch(defaultPlan, async () => new Response('{"code":9223372036854775807,"message":"default","detail":null}', { status: 422, headers: { "Content-Type": "application/json" } }))("http://number.test/v1/number/echo", options);
  check((await fallback.json() as PrecisionError).code === "9223372036854775807", "Default status schema"); cases.push("declared-default-response-schema");
  const cts = new AbortController(); cts.abort(); let requests = 0; let canceled = false;
  try { await createNumberFetch(plan, async () => { requests++; throw new Error("Canceled request reached transport"); })("http://number.test/v1/number/echo", { ...options, signal: cts.signal }); }
  catch (error) { canceled = error instanceof DOMException && error.name === "AbortError"; }
  check(canceled && requests === 0, "Pre-cancellation propagation"); cases.push("cancellation-before-send");
  const during = new AbortController(); let released = false;
  const stream = new ReadableStream<Uint8Array>({ start() { setTimeout(() => during.abort(), 10); }, cancel() { released = true; } });
  canceled = false;
  try { await createNumberFetch(plan, async () => new Response(stream, { headers: { "Content-Type": "application/json" } }))("http://number.test/v1/number/echo", { ...options, signal: during.signal }); }
  catch (error) { canceled = error instanceof DOMException && error.name === "AbortError"; }
  check(canceled && released, "Cancellation during response read"); cases.push("cancellation-during-body-read-releases-reader");
}
async function http(): Promise<void> {
  const base = process.argv[2]; check(base, "Usage: Program.js <base-url|--codec> <plan> <vectors>");
  check(scalarTypes && arrayType && dictionaryType && nullableType && errorType, "Generated exact DTO field types"); cases.push("generated-string-field-types");
  let requests = 0;
  const inner: FetchLike = async (input, init) => {
    requests++; const response = await fetch(input, init);
    exchanges.push({ request: init?.body == null ? "" : String(init.body), response: await response.clone().text(), status: response.status, numberWireHeader: response.headers.get("X-Number-Wire"),
      path: new URL(String(input)).pathname, pathId: response.headers.get("X-Path-Id"), pathRoute: response.headers.get("X-Path-Route") });
    return response;
  };
  const adapted = createNumberFetch(plan, inner);
  const client = new NumberClient(base, { fetch: adapted });
  for (const id of ["42", "slug_Ab-~9", "release.v1", "a..b", ".leading", "trailing.", "..."]) {
    const item = await client.item({ requestOnly: "9223372036854775807" }, id);
    const exchange = exchanges[exchanges.length - 1];
    check(item.responseOnly === "18446744073709551615" && item.requestOnly == null, "Template generated DTO roundtrip");
    check(exchange.path === "/v1/number/items/" + id && exchange.pathId === id && exchange.pathRoute === "template", "Template route/header identity");
    check(exchange.request === '{"requestOnly":9223372036854775807}' && exchange.response === '{"responseOnly":18446744073709551615}', "Template native numeric wire");
    cases.push("http-template-generated-client:" + id);
  }
  check((await client.readItem("42")).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === "template", "Template GET method");
  cases.push("http-template-get-generated-client");
  check((await client.readItem("release.v1")).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathId === "release.v1", "Dotted template GET method");
  cases.push("http-dotted-template-get-generated-client");
  check((await client.staticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === "static" && exchanges[exchanges.length - 1].pathId === "static", "Static route priority");
  check(exchanges[exchanges.length - 1].request === "", "Static route must not require the template request body");
  cases.push("http-static-priority-generated-client");
  check((await client.dottedStaticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === "static" && exchanges[exchanges.length - 1].pathId === "static.v1", "Dotted static route priority");
  check(exchanges[exchanges.length - 1].request === "", "Dotted static route must not require the template request body");
  cases.push("http-dotted-static-priority-generated-client");
  const pathBefore = requests;
  const pathServerBefore = (await (await fetch(base + "/stats")).json() as { requests: number }).requests;
  for (const id of ["", ".", "..", "a/b", "a%2Fb", "a%2Eb", "a%252Eb", "中文", "bad value", "a/../42"])
    await rejectAsync(() => client.item({ requestOnly: "9223372036854775807" }, id), "http-template-invalid-id-before-send:" + id);
  await rejectAsync(() => client.readItem("static"), "http-static-method-miss-does-not-use-template");
  await rejectAsync(() => client.readItem("static.v1"), "http-dotted-static-method-miss-does-not-use-template");
  check(requests === pathBefore && (await (await fetch(base + "/stats")).json() as { requests: number }).requests === pathServerBefore, "Invalid template variable reached server");
  cases.push("http-template-invalid-id-server-request-count-zero");
  const directional = await client.directional({ requestOnly: "9223372036854775807" });
  check(directional.responseOnly === "18446744073709551615" && directional.requestOnly == null, "Directional generated DTO roundtrip");
  check(exchanges[exchanges.length - 1].request === '{"requestOnly":9223372036854775807}', "ReadOnly leaked onto wire");
  cases.push("http-directional-required-generated-client");
  const optional = await client.optional();
  check(optional.responseOnly === "18446744073709551615", "Optional empty body must still adapt response");
  cases.push("http-optional-body-generated-client");
  check((await client.optional({ requestOnly: "9223372036854775807" })).responseOnly === "18446744073709551615", "Present optional body still adapted");
  cases.push("http-optional-present-body-generated-client");
  const beforeRequired = requests;
  await rejectAsync(() => adapted(base + "/v1/number/directional", { method: "POST" }), "http-required-body-omission-rejected");
  check(requests === beforeRequired, "Missing required body reached server");
  const viewPath = process.argv[3].replace(/[^\\/]+$/, "internal-dto.openapi.json");
  const view = JSON.parse(fs.readFileSync(viewPath, "utf-8")) as { paths: Record<string, { post: { requestBody: { content: Record<string, { examples: Record<string, { value: ExactPayload }> }> } } }> };
  const example = view.paths["/v1/number/echo"].post.requestBody.content["application/json"].examples.limits.value;
  example.shared = { signed: "0", label: "" }; example.otherShared = { signed: "0", label: "" };
  example.label = ""; example.ratio = 1.25; example.constrainedAmount = "0.2";
  checkPayload(await client.echo(example), example); checkWire(exchanges[exchanges.length - 1], example); cases.push("http-projected-openapi-example-with-optional-defaults");
  for (const [index, signed] of signedValues.entries()) {
    const body = payload(signed, index % 2 === 0 ? null : signed);
    checkPayload(await client.echo(body), body); checkWire(exchanges[exchanges.length - 1], body); cases.push("http-roundtrip:" + signed);
  }
  for (const amount of ["0.1", "12345678901234567890123456.78", "79228162514264337593543950335", "-79228162514264337593543950335", "0.0000000000000000000000000001"]) {
    const body = payload("0", null); body.amount = amount; body.unsigned = "0"; body.kind = "0";
    checkPayload(await client.echo(body), body); checkWire(exchanges[exchanges.length - 1], body); cases.push("http-decimal:" + amount);
  }
  const equivalent = payload("9.007199254740993e15", "-0"); equivalent.amount = "100.00e-2"; equivalent.unsigned = "18446744073709551615.0"; equivalent.responseMode = "equivalent";
  const canonical = payload("9007199254740993", "0"); canonical.amount = "1"; canonical.responseMode = "equivalent";
  checkPayload(await client.echo(equivalent), canonical); checkWire(exchanges[exchanges.length - 1], canonical); cases.push("http-integral-fraction-exponent-equivalence");
  const errorPayload = payload("-9223372036854775808", "9223372036854775807"); errorPayload.forceError = true;
  let caught: PrecisionError | undefined;
  try { await client.echo(errorPayload); } catch (error) { caught = error as PrecisionError; }
  check(caught?.code === "9223372036854775807" && caught.detail, "Typed 400 exact code/detail"); checkPayload(caught.detail as ExactPayload, errorPayload);
  const typedWire = JSON.parse(rewriteJson(exchanges[exchanges.length - 1].response, plan, "/components/schemas/PrecisionError", "response")) as PrecisionError;
  check(typedWire.code === "9223372036854775807" && typedWire.detail, "400 wire number code"); checkPayload(typedWire.detail as ExactPayload, errorPayload); cases.push("http-declared-400-code-and-detail");
  const valid = payload("9223372036854775807", null); const before = requests;
  const serverBefore = (await (await fetch(base + "/stats")).json() as { requests: number }).requests;
  await rejectAsync(() => new NumberClient(base + "/gateway", { fetch: adapted }).echo(payload("0", null)), "http-generated-client-wrong-basepath-before-send");
  for (const item of vectors.requestRejections) {
    const raw = "{" + Object.entries(valid).map(([key, value]) => JSON.stringify(key) + ":" + (key === item.field ? item.token : JSON.stringify(value))).join(",") + "}";
    await rejectAsync(() => adapted(base + "/v1/number/echo", { method: "POST", headers: { "Content-Type": "application/json" }, body: raw }), "http-reject-before-send:" + item.name);
    check(requests === before, "Invalid SDK input reached transport");
  }
  await rejectAsync(() => client.echo(payload("1\n", null)), "http-generated-client-invalid-text-before-send");
  const ordinaryNumber = payload("0", null); ordinaryNumber.signed = 9007199254740993 as unknown as string;
  await rejectAsync(() => client.echo(ordinaryNumber), "http-generated-client-ordinary-number-before-send");
  const serverAfter = (await (await fetch(base + "/stats")).json() as { requests: number }).requests;
  check(requests === before && serverBefore === serverAfter, "Invalid SDK input reached server"); cases.push("http-invalid-sdk-input-server-request-count-zero");
  for (const mode of vectors.responseRejections) {
    const body = payload("9223372036854775807", null); body.responseMode = mode;
    await rejectAsync(() => client.echo(body), "http-reject-response-before-dto:" + mode);
  }
  const unknown = payload("9223372036854775807", null); unknown.responseMode = "unknown";
  let unknownCaught = false;
  try { await client.echo(unknown); } catch (error) { check(ApiException.isApiException(error) && error.status === 503 && error.response.includes('"signed":9223372036854775807'), "Unknown error raw boundary"); unknownCaught = true; }
  check(unknownCaught, "Unknown error missing"); cases.push("http-unknown-error-keeps-raw-number-text");
  const cts = new AbortController(); const timer = setTimeout(() => cts.abort(), 100);
  const cancelClient = new NumberClient(base, { fetch: (input, init) => adapted(input, { ...init, signal: cts.signal }) });
  const delayed = payload("0", null); delayed.responseMode = "delay"; let canceled = false;
  try { await cancelClient.echo(delayed); } catch (error) { canceled = error instanceof DOMException && error.name === "AbortError"; } finally { clearTimeout(timer); }
  check(canceled, "HTTP cancellation not propagated"); cases.push("http-cancellation");
}
const work = process.argv[2] === "--codec" ? codec : http;
work().then(() => console.log("SDK_NUMBER_TYPESCRIPT_RESULT " + JSON.stringify({ status: "PASS", mode: process.argv[2] === "--codec" ? "codec" : "http", passed: cases.length, cases, exchanges }))).catch((error: unknown) => {
  console.error(error); console.log("SDK_NUMBER_TYPESCRIPT_RESULT " + JSON.stringify({ status: "FAIL", passed: cases.length, cases, exchanges, failure: String(error) })); process.exitCode = 1;
});
