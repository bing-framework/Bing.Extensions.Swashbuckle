import { NumberClient, ExactPayload, PrecisionError } from "../generated/Client.js";
import { createNumberFetch, NumberPlan, NumberWireError, rewriteJson } from "../runtime/numberWire.js";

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
  const pointer = "/components/schemas/ExactPayload";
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
  for (const amount of ["0.1", "79228162514264337593543950335", "-79228162514264337593543950335", "0.0000000000000000000000000001"]) {
    const body = payload("0", amount); equal(await client.echo(body), body);
    equal(JSON.parse(rewriteJson(exchanges[exchanges.length - 1].response, plan, pointer, "response")), body);
    cases.push("browser-decimal:" + amount);
  }
  check((await client.directional({ requestOnly: "9223372036854775807" })).responseOnly === "18446744073709551615", "directional response");
  check(exchanges[exchanges.length - 1].request === '{"requestOnly":9223372036854775807}', "readOnly leaked"); cases.push("browser-directional-fields");
  check((await client.optional()).responseOnly === "18446744073709551615", "optional absent response");
  check(exchanges[exchanges.length - 1].request === "", "optional body present"); cases.push("browser-optional-absent");
  check((await client.optional({ requestOnly: "9223372036854775807" })).responseOnly === "18446744073709551615", "optional present response"); cases.push("browser-optional-present");
  for (const id of ['42', 'order-42_A~', 'release.v1', 'a..b', '.leading', 'trailing.', '...']) {
    check((await client.item({ requestOnly: "9223372036854775807" }, id)).responseOnly === "18446744073709551615", 'template response');
    const wire = exchanges[exchanges.length - 1];
    check(new URL(wire.url).pathname === '/v1/number/items/' + id && wire.pathId === id && wire.pathRoute === 'template' && wire.request === '{"requestOnly":9223372036854775807}' && wire.response === '{"responseOnly":18446744073709551615}', 'template wire');
    cases.push('browser-generated-template:' + id);
  }
  check((await client.readItem('42')).responseOnly === "18446744073709551615", 'GET template response'); cases.push('browser-template-get');
  check((await client.readItem('release.v1')).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathId === 'release.v1', 'dotted GET template response'); cases.push('browser-dotted-template-get');
  check((await client.staticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === 'static', 'static precedence'); cases.push('browser-static-precedence');
  check((await client.dottedStaticItem()).responseOnly === "18446744073709551615" && exchanges[exchanges.length - 1].pathRoute === 'static' && exchanges[exchanges.length - 1].pathId === 'static.v1' && exchanges[exchanges.length - 1].request === '', 'dotted static precedence'); cases.push('browser-dotted-static-precedence');
  const normalized = new URL(location.origin + '/v1/number/items/ignored/../release.v1');
  check(normalized.pathname === '/v1/number/items/release.v1', 'pre-normalized observable URL');
  const normalizedResponse = await adapted(normalized);
  check((await normalizedResponse.json()).responseOnly === '18446744073709551615' && exchanges[exchanges.length - 1].pathId === 'release.v1', 'pre-normalized dotted value response');
  cases.push('browser-pre-normalized-url-observable-dotted-value');
  const errorBody = payload(); errorBody.forceError = true;
  let typed: PrecisionError | undefined;
  try { await client.echo(errorBody); } catch (error) { typed = error as PrecisionError; }
  check(typed?.code === "9223372036854775807" && typed.detail, "400 precision"); equal(typed.detail as ExactPayload, errorBody); cases.push("browser-typed-400");
  const before = calls;
  const stats = async () => (await (await fetch("/stats")).json() as { requests: number }).requests;
  const serverBefore = await stats();
  await reject(() => client.readItem('static'), 'browser-static-method-shadow-before-send');
  await reject(() => client.readItem('static.v1'), 'browser-dotted-static-method-shadow-before-send');
  await reject(() => adapted(location.origin + '/v1/number/items/release.v1', { method: 'DELETE' }), 'browser-dotted-template-method-before-send');
  for (const id of ['', '.', '..', 'a/b', 'a%2Fb', 'a%2Eb', 'a%252Eb', '中文'])
    await reject(() => client.item({ requestOnly: "9223372036854775807" }, id), 'browser-unsafe-path-before-send:' + id);
  await reject(() => client.echo(payload("9223372036854775808")), "browser-int64-overflow-before-send");
  await reject(() => client.echo(payload("1\n")), "browser-injected-number-before-send");
  const imprecise = payload(); imprecise.signed = 9007199254740993 as unknown as string;
  await reject(() => client.echo(imprecise), "browser-number-input-before-send");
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
