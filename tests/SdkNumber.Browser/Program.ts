import { NumberClient, ExactPayload, PrecisionError, LedgerChange, CounterChange, ChargeChange } from "../generated/Client.js";
import { createNumberFetch, NumberPlan, NumberWireError, rewriteJson } from "../runtime/numberWire.js";

type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
const adjustmentType: Equal<ExactPayload["adjustment"], LedgerChange | null | undefined> = true;
const ledgerDeltaType: Equal<LedgerChange["delta"], string> = true;
const counterRevisionType: Equal<CounterChange["revision"], string> = true;
const chargeFeeType: Equal<ChargeChange["fee"], string> = true;

// Runs inside Chromium: no Node shims and no replacement for browser Fetch/Streams.
export async function run(plan: NumberPlan) {
  const cases: string[] = [];
  const exchanges: { url: string; request: string; response: string; status: number; pathId: string | null; pathRoute: string | null }[] = [];
  let calls = 0;
  function check(value: unknown, name: string): asserts value { if (!value) throw new Error(name); }
  const adapted = createNumberFetch(plan, async (input, init) => {
    calls++;
    const response = await fetch(input, init);
    exchanges.push({ url: String(input), request: String(init?.body ?? ""), response: await response.clone().text(), status: response.status,
      pathId: response.headers.get('X-Path-Id'), pathRoute: response.headers.get('X-Path-Route') });
    return response;
  });
  const client = new NumberClient(location.origin, { fetch: adapted });
  const decodeId = (value: string | null): string => value == null ? "" : decodeURIComponent(value);
  const itemPath = (id: string): string => "/v1/number/items/" + encodeURIComponent(id);
  const pointer = "/components/schemas/ExactPayload";
  const adjustmentPointer = pointer + "/properties/adjustment";
  const directionalPointer = "/components/schemas/DirectionalPayload";
  function payload(signed = "9007199254740993", amount = "12345678901234567890123456.78"): ExactPayload {
    return { signed, unsigned: "18446744073709551615", amount, kind: "9223372036854775807", nullableSigned: null,
      signedValues: ["-9223372036854775808", "9223372036854775807", "9007199254740993"],
      amountsByKey: { "中文😀": "0.1", "tiny": "0.0000000000000000000000000001", "max": "79228162514264337593543950335" },
      constrainedAmount: "0.2", shared: { signed: "9223372036854775807", label: "shared" },
      otherShared: { signed: "-9223372036854775808", label: "other" }, label: "普通文本😀", ratio: 1.25, forceError: false };
  }
  function equal(actual: ExactPayload, expected: ExactPayload) {
    for (const name of ["signed", "unsigned", "amount", "kind", "nullableSigned", "constrainedAmount", "label", "ratio"] as const)
      check(actual[name] === expected[name], "changed field: " + name);
    check(JSON.stringify(actual.signedValues) === JSON.stringify(expected.signedValues), "array precision");
    check(JSON.stringify(actual.amountsByKey) === JSON.stringify(expected.amountsByKey), "dictionary precision");
    check(actual.shared?.signed === expected.shared?.signed && actual.otherShared?.signed === expected.otherShared?.signed, "reference precision");
    if (expected.adjustment !== undefined)
      check(JSON.stringify(actual.adjustment) === JSON.stringify(expected.adjustment), "adjustment discriminator precision: " + JSON.stringify(actual.adjustment));
    else check(actual.adjustment == null, "unexpected adjustment field: " + JSON.stringify(actual.adjustment));
  }
  async function reject(action: () => Promise<unknown>, name: string) {
    let failed = false;
    try { await action(); } catch (error) { if (!(error instanceof NumberWireError)) throw error; failed = true; }
    check(failed, "expected controlled rejection: " + name); cases.push(name);
  }
  for (const signed of ["9007199254740991", "9007199254740992", "9007199254740993", "-9007199254740993", "-9223372036854775808", "9223372036854775807"]) {
    const body = payload(signed);
    equal(await client.echo(body), body);
    const wire = exchanges[exchanges.length - 1];
    // This verifies actual Fetch payloads were number tokens, not strings.
    equal(JSON.parse(rewriteJson(wire.request, plan, pointer, "response")), body);
    equal(JSON.parse(rewriteJson(wire.response, plan, pointer, "response")), body);
    cases.push("browser-int64-number-wire:" + signed);
  }
  const preciseNullable = payload();
  preciseNullable.nullableSigned = "9007199254740993";
  check((await client.echo(preciseNullable)).nullableSigned === "9007199254740993", "nullable int64 DTO roundtrip");
  const preciseWire = exchanges[exchanges.length - 1];
  check(preciseWire.request.includes('"nullableSigned":9007199254740993') && preciseWire.response.includes('"nullableSigned":9007199254740993'), "nullable int64 must keep unquoted number tokens on the raw wire");
  check(!preciseWire.request.includes('"nullableSigned":"9007199254740993"') && !preciseWire.response.includes('"nullableSigned":"9007199254740993"'), "nullable int64 must not be quoted on the raw wire");
  cases.push("browser-nullable-int64-unquoted-number-token");
  const explicitNull = payload();
  explicitNull.nullableSigned = null;
  check((await client.echo(explicitNull)).nullableSigned == null, "nullable explicit null DTO roundtrip");
  const nullWire = exchanges[exchanges.length - 1];
  check(nullWire.request.includes('"nullableSigned":null') && nullWire.response.includes('"nullableSigned":null'), "nullable explicit null must stay an unquoted null token on the raw wire");
  check(!nullWire.request.includes('"nullableSigned":"null"') && !nullWire.response.includes('"nullableSigned":"null"'), "nullable explicit null must not be quoted on the raw wire");
  cases.push("browser-nullable-explicit-null-token");
  for (const amount of ["0.1", "79228162514264337593543950335", "-79228162514264337593543950335", "0.0000000000000000000000000001"]) {
    const body = payload("0", amount); equal(await client.echo(body), body);
    equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].response, plan, pointer, "response")), body);
    cases.push("browser-decimal:" + amount);
  }
  const counter = payload("0");
  const counterAdjustment: CounterChange = { kind: "counter", delta: "9223372036854775807", revision: "18446744073709551615" };
  counter.adjustment = counterAdjustment;
  const counterExpected = JSON.parse(JSON.stringify(counter)) as ExactPayload;
  equal(await client.echo(counter), counterExpected);
  equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].request, plan, pointer, "response")), counterExpected);
  equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].response, plan, pointer, "response")), counterExpected);
  cases.push("browser-discriminator-counter-roundtrip");
  const charge = payload("0");
  const chargeAdjustment: ChargeChange = { kind: "charge", delta: "12345678901234567890.12345678", fee: "0.1" };
  charge.adjustment = chargeAdjustment;
  const chargeExpected = JSON.parse(JSON.stringify(charge)) as ExactPayload;
  equal(await client.echo(charge), chargeExpected);
  equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].request, plan, pointer, "response")), chargeExpected);
  equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].response, plan, pointer, "response")), chargeExpected);
  cases.push("browser-discriminator-charge-roundtrip");
  check((await client.directional({ requestOnly: "9223372036854775807" })).responseOnly === "18446744073709551615", "directional response");
  check(exchanges[exchanges.length - 1].request === '{"requestOnly":9223372036854775807}', "readOnly leaked"); cases.push("browser-directional-fields");
  await reject(async () => rewriteJson('{"responseOnly":18446744073709551614,"requestOnly":null}', plan, directionalPointer, "response"), "browser-directional-response-number-enum-rejects-adjacent-uint64");
  check((await client.optional()).responseOnly === "18446744073709551615", "optional absent response");
  check(exchanges[exchanges.length - 1].request === "", "optional body present"); cases.push("browser-optional-absent");
  check((await client.optional({ requestOnly: "9223372036854775807" })).responseOnly === "18446744073709551615", "optional present response"); cases.push("browser-optional-present");
  const unicodeIds = ['订单-42.é', 'é', '中文.发布', '😀', 'a😀b.é'];
  for (const id of ['42', 'order-42_A~', 'release.v1', 'a..b', '.leading', 'trailing.', '...', ...unicodeIds]) {
    check((await client.item({ requestOnly: "9223372036854775807" }, id)).responseOnly === "18446744073709551615", 'template response');
    const wire = exchanges[exchanges.length - 1];
    check(new URL(wire.url).pathname === itemPath(id) && decodeId(wire.pathId) === id && wire.pathRoute === 'template' && wire.request === '{"requestOnly":9223372036854775807}' && wire.response === '{"responseOnly":18446744073709551615}', 'template wire');
    if (/[^\x00-\x7F]/.test(id)) check(/\/v1\/number\/items\/.*%[0-9A-F]{2}/.test(new URL(wire.url).pathname), 'unicode path must be percent encoded in the browser');
    cases.push('browser-generated-template:' + id);
  }
  check((await client.readItem('42')).responseOnly === "18446744073709551615", 'GET template response'); cases.push('browser-template-get');
  check((await client.readItem('release.v1')).responseOnly === "18446744073709551615" && decodeId(exchanges[exchanges.length - 1].pathId) === 'release.v1', 'dotted GET template response'); cases.push('browser-dotted-template-get');
  for (const id of ['订单-42.é', 'é', '😀']) {
    check((await client.readItem(id)).responseOnly === "18446744073709551615", 'unicode GET template response: ' + id);
    const wire = exchanges[exchanges.length - 1];
    check(new URL(wire.url).pathname === itemPath(id) && decodeId(wire.pathId) === id && wire.pathRoute === 'template', 'unicode GET route/header identity: ' + id);
    check(/\/v1\/number\/items\/.*%[0-9A-F]{2}/.test(new URL(wire.url).pathname), 'unicode GET path must be percent encoded in the browser: ' + id);
    cases.push('browser-unicode-template-get:' + id);
  }
  check((await client.staticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === 'static', 'static precedence'); cases.push('browser-static-precedence');
  check((await client.dottedStaticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === 'static' && decodeId(exchanges[exchanges.length - 1].pathId) === 'static.v1' && exchanges[exchanges.length - 1].request === '', 'dotted static precedence'); cases.push('browser-dotted-static-precedence');
  for (const [raw, expected] of [['%73tatic', 'static'], ['%73tatic.v1', 'static.v1']] as const) {
    const response = await adapted(location.origin + '/v1/number/items/' + raw, { method: 'POST' });
    check((await response.json() as { responseOnly: string }).responseOnly === '18446744073709551615', 'percent-encoded static response: ' + raw);
    const wire = exchanges[exchanges.length - 1];
    check(wire.pathRoute === 'static' && decodeId(wire.pathId) === expected, 'percent-encoded static precedence: ' + raw);
    cases.push('browser-percent-encoded-static-precedence:' + raw);
  }
  const encodedUnicode = await adapted(location.origin + '/v1/number/items/' + encodeURIComponent('订单-42.é'), { method: 'GET' });
  check((await encodedUnicode.json() as { responseOnly: string }).responseOnly === '18446744073709551615' && decodeId(exchanges[exchanges.length - 1].pathId) === '订单-42.é', 'encoded unicode raw GET request');
  cases.push('browser-percent-encoded-unicode-get');
  const normalized = new URL(location.origin + '/v1/number/items/ignored/../release.v1');
  check(normalized.pathname === '/v1/number/items/release.v1', 'pre-normalized observable URL');
  const normalizedResponse = await adapted(normalized);
  check((await normalizedResponse.json()).responseOnly === '18446744073709551615' && exchanges[exchanges.length - 1].pathId === 'release.v1', 'pre-normalized dotted value response');
  cases.push('browser-pre-normalized-url-observable-dotted-value');
  const errorBody = payload(); errorBody.forceError = true;
  const errorAdjustment: ChargeChange = { kind: "charge", delta: "12345678901234567890.12345678", fee: "0.1" };
  errorBody.adjustment = errorAdjustment;
  let typed: PrecisionError | undefined;
  try { await client.echo(errorBody); } catch (error) { typed = error as PrecisionError; }
  check(typed?.code === "9223372036854775807" && typed.detail, "400 precision"); equal(typed.detail as ExactPayload, errorBody); cases.push("browser-typed-400");
  const before = calls;
  const stats = async () => (await (await fetch("/stats")).json() as { requests: number }).requests;
  const serverBefore = await stats();
  await reject(() => client.readItem('static'), 'browser-static-method-shadow-before-send');
  await reject(() => client.readItem('static.v1'), 'browser-dotted-static-method-shadow-before-send');
  await reject(() => adapted(location.origin + '/v1/number/items/release.v1', { method: 'DELETE' }), 'browser-dotted-template-method-before-send');
  for (const id of ['', '.', '..', 'a/b', 'a%2Fb', 'a%2Eb', 'a%252Eb', 'bad value', 'a\\b', 'go\nod', 'a\tb', '订单\u0000', '\u00A0', '%7B', '%61'])
    await reject(() => client.item({ requestOnly: "9223372036854775807" }, id), 'browser-unsafe-path-before-send:' + id.replace(/\s/g, '_'));
  await reject(() => adapted(location.origin + '/v1/number/items/%EF%BB%BF', { method: 'GET' }), 'browser-encoded-bom-before-send');
  await reject(() => client.echo(payload("9223372036854775808")), "browser-int64-overflow-before-send");
  await reject(() => client.echo(payload("1\n")), "browser-injected-number-before-send");
  const imprecise = payload(); imprecise.signed = 9007199254740993 as unknown as string;
  await reject(() => client.echo(imprecise), "browser-number-input-before-send");
  const inactive = payload();
  const inactiveAdjustment: LedgerChange = { kind: "counter", delta: "1", revision: "1", fee: "0.1" };
  inactive.adjustment = inactiveAdjustment;
  await reject(() => client.echo(inactive), "browser-discriminator-inactive-field-before-send");
  const missingFee = payload();
  const missingFeeAdjustment: LedgerChange = { kind: "charge", delta: "0.1" };
  missingFee.adjustment = missingFeeAdjustment;
  await reject(() => client.echo(missingFee), "browser-discriminator-missing-branch-field-before-send");
  const unknownTag = payload();
  const unknownTagAdjustment: LedgerChange = { kind: "other", delta: "1", revision: "1" };
  unknownTag.adjustment = unknownTagAdjustment;
  await reject(() => client.echo(unknownTag), "browser-discriminator-unknown-label-before-send");
  await reject(() => new NumberClient(location.origin + "/wrong", { fetch: adapted }).echo(payload()), "browser-unknown-route-before-send");
  await reject(() => adapted(location.origin + "/v1/number/directional", { method: "POST" }), "browser-required-body-before-send");
  check(calls === before && await stats() === serverBefore, "invalid requests reached network"); cases.push("browser-invalid-server-count-zero");
  const bounded = structuredClone(plan);
  bounded.budgets.maxBodyBytes = new TextEncoder().encode('{"responseOnly":"18446744073709551615"}').length - 1;
  const boundedClient = new NumberClient(location.origin, { fetch: createNumberFetch(bounded, fetch) });
  await reject(() => boundedClient.optional(), "browser-rewritten-response-byte-budget");
  for (const mode of ["string-token", "range", "scale", "duplicate", "trailing"]) {
    const body = payload(); body.responseMode = mode;
    await reject(() => client.echo(body), "browser-response-rejected-before-dto:" + mode);
  }
  const abort = new AbortController();
  const cancelClient = new NumberClient(location.origin, { fetch: (input, init) => adapted(input, { ...init, signal: abort.signal }) });
  const delayed = payload("0"); delayed.responseMode = "delay";
  const timer = setTimeout(() => abort.abort(), 150);
  let canceled = false;
  try { await cancelClient.echo(delayed); } catch (error) { canceled = error instanceof DOMException && error.name === "AbortError"; }
  finally { clearTimeout(timer); }
  check(canceled, "browser cancellation"); cases.push("browser-native-fetch-abort");
  return { status: "PASS", passed: cases.length, cases, exchanges };
}
