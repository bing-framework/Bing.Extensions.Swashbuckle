import { ExactClient, ExactPayload, PrecisionError } from "__GENERATED_CLIENT__";

declare const process: { argv: string[]; exitCode: number };
type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
const scalarTypes: Equal<ExactPayload["signed" | "unsigned" | "amount" | "kind"], string> = true;
const arrayType: Equal<ExactPayload["signedValues"][number], string> = true;
const dictionaryType: Equal<ExactPayload["amountsByKey"][string], string> = true;
const nullableType: Equal<ExactPayload["nullableSigned"], string | null | undefined> = true;
const errorType: Equal<PrecisionError["code"], string> = true;
const cases: string[] = [];
const exchanges: { request: string; response: string; status: number }[] = [];
const signedValues = [
  "9007199254740990", "9007199254740991", "9007199254740992", "9007199254740993",
  "-9007199254740990", "-9007199254740991", "-9007199254740992", "-9007199254740993",
  "-9223372036854775808", "9223372036854775807"
];

function check(condition: unknown, message: string): asserts condition {
  if (!condition) throw new Error(message);
}

function payload(signed: string, nullableSigned: string | null): ExactPayload {
  return {
    signed, unsigned: "18446744073709551615", amount: "12345678901234567890123456.78",
    kind: signed.startsWith("-") ? "-9223372036854775808" : "9223372036854775807", nullableSigned,
    signedValues, amountsByKey: {
      fraction: "-12345678901234567890123456.78", max: "79228162514264337593543950335",
      min: "-79228162514264337593543950335", tiny: "0.0000000000000000000000000001"
    }
  };
}

function checkPayload(value: ExactPayload, expected: ExactPayload): void {
  for (const key of ["signed", "unsigned", "amount", "kind"] as const)
    check(typeof value[key] === "string" && value[key] === expected[key], "Exact string changed: " + key);
  check(value.nullableSigned === expected.nullableSigned, "Nullable string changed");
  check(value.signedValues.length === expected.signedValues.length && value.signedValues.every((entry, index) =>
    typeof entry === "string" && entry === expected.signedValues[index]), "String array changed");
  check(Object.keys(value.amountsByKey).length === Object.keys(expected.amountsByKey).length, "Dictionary size changed");
  for (const [key, entry] of Object.entries(expected.amountsByKey))
    check(typeof value.amountsByKey[key] === "string" && value.amountsByKey[key] === entry, "Dictionary string changed");
}

async function main(): Promise<void> {
  const baseUrl = process.argv[2];
  check(baseUrl, "Usage: Program.js <base-url>");
  check(scalarTypes && arrayType && dictionaryType && nullableType && errorType, "Generated field types changed");
  cases.push("generated-string-field-types");
  const client = new ExactClient(baseUrl, {
    fetch: async (url, init) => {
      const response = await fetch(url, init);
      exchanges.push({ request: String(init?.body), response: await response.clone().text(), status: response.status });
      return response;
    }
  });
  for (const [index, signed] of signedValues.entries()) {
    const body = payload(signed, index % 2 === 0 ? null : signed);
    const result = await client.echo(body);
    checkPayload(result, body);
    const wire = exchanges[exchanges.length - 1];
    check(wire.status === 200, "Wrong successful status");
    checkPayload(JSON.parse(wire.request) as ExactPayload, body);
    checkPayload(JSON.parse(wire.response) as ExactPayload, body);
    cases.push("roundtrip:" + signed);
  }
  const errorPayload = payload("-9223372036854775808", "9223372036854775807");
  errorPayload.forceError = true;
  let caught: PrecisionError | undefined;
  try { await client.echo(errorPayload); } catch (error) { caught = error as PrecisionError; }
  check(caught?.code === "9223372036854775807", "400 exact error code changed");
  check(caught.detail, "400 detail missing");
  checkPayload(caught.detail as ExactPayload, errorPayload);
  const wireError = JSON.parse(exchanges[exchanges.length - 1].response) as PrecisionError;
  check(typeof wireError.code === "string", "400 code is a number token");
  checkPayload(wireError.detail as ExactPayload, errorPayload);
  cases.push("typed-error-400-exact-code-and-detail");

  const valid = payload("9223372036854775807", null);
  const invalid: { field: string; token: string; name: string }[] = [
    { field: "signed", token: "9223372036854775807", name: "number-token-signed" },
    { field: "unsigned", token: "18446744073709551615", name: "number-token-unsigned" },
    { field: "amount", token: "12345678901234567890123456.78", name: "number-token-decimal" },
    { field: "kind", token: "9223372036854775807", name: "number-token-enum" },
    { field: "nullableSigned", token: "1", name: "number-token-nullable" },
    { field: "signedValues", token: "[9007199254740993]", name: "number-token-array" },
    { field: "amountsByKey", token: '{"fraction":12345678901234567890123456.78}', name: "number-token-dictionary" }
  ];
  for (const value of ["9223372036854775808", "-9223372036854775809", "+1", "01", "-0", "1.0", "1e3", "1\n", " 1"])
    invalid.push({ field: "signed", token: JSON.stringify(value), name: "invalid-signed:" + value.replace("\n", "\\n") });
  for (const value of ["18446744073709551616", "-1", "01"])
    invalid.push({ field: "unsigned", token: JSON.stringify(value), name: "invalid-unsigned:" + value });
  for (const value of ["79228162514264337593543950336", "0.00000000000000000000000000001", "7.92281625142643375935439503351", "1e3", ".5", "1.", "+1", "01.5"])
    invalid.push({ field: "amount", token: JSON.stringify(value), name: "invalid-decimal:" + value });
  for (const value of ["1", "9223372036854775807\n", "00"])
    invalid.push({ field: "kind", token: JSON.stringify(value), name: "outside-enum:" + value.replace("\n", "\\n") });
  for (const item of invalid) {
    // Numeric negative tests are raw JSON text; JavaScript never parses their large numbers.
    const request = "{" + Object.entries(valid).map(([key, value]) => JSON.stringify(key) + ":" +
      (key === item.field ? item.token : JSON.stringify(value))).join(",") + "}";
    const response = await fetch(baseUrl + "/v2/exact/echo", { method: "POST", headers: { "Content-Type": "application/json" }, body: request });
    const text = await response.text();
    exchanges.push({ request, response: text, status: response.status });
    check(response.status === 400, "API accepted " + item.name);
    const result = JSON.parse(text) as PrecisionError;
    check(typeof result.code === "string" && result.code === "9223372036854775807", "400 code lost precision");
    cases.push(item.name);
  }
}

main().then(() => {
  console.log("SDK_PRECISION_TYPESCRIPT_RESULT " + JSON.stringify({ status: "PASS", passed: cases.length, cases, exchanges }));
}).catch((error: unknown) => {
  console.error(error);
  console.log("SDK_PRECISION_TYPESCRIPT_RESULT " + JSON.stringify({ status: "FAIL", passed: cases.length, cases, exchanges, failure: String(error) }));
  process.exitCode = 1;
});
