import {
  ApiClient,
  SampleValue
} from "../../artifacts/native-openapi/sdk-values/typescript/Values31";

declare const process: { argv: string[]; exitCode: number };

type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
type Expect<T extends true> = T;

type _Value = Expect<Equal<SampleValue["value"], number | string | null>>;
type _State = Expect<Equal<SampleValue["state"], "approved">>;
type _Code = Expect<Equal<SampleValue["code"], "A">>;
type _Extra = Expect<Equal<SampleValue["extra"], unknown>>;
type _Enabled = Expect<Equal<SampleValue["enabled"], true>>;
type _Steps = Expect<Equal<SampleValue["steps"], (boolean | string)[]>>;

function checkCompileOnlyErrors(client: ApiClient): void {
  const base: SampleValue = { value: 42, state: "approved", code: "A", extra: { a: [1, true, null] }, enabled: true, steps: [true, "step"] };
  // @ts-expect-error 缺少必填属性 steps
  const missing: SampleValue = { value: 1, state: "approved", code: "A", extra: null, enabled: true };
  // @ts-expect-error state 只允许常量 approved
  const badState: SampleValue = { ...base, state: "rejected" };
  // @ts-expect-error code 只允许常量 A
  const badCode: SampleValue = { ...base, code: "B" };
  // @ts-expect-error enabled 只允许常量 true
  const badEnabled: SampleValue = { ...base, enabled: false };
  // @ts-expect-error value 不接受 boolean 分支
  const badValue: SampleValue = { ...base, value: true };
  // @ts-expect-error steps 不接受 number 元素
  const badSteps: SampleValue = { ...base, steps: [true, 1] };
  // @ts-expect-error echoValue 拒绝缺少必填字段的参数
  client.echoValue({ value: 42 });
  void [missing, badState, badCode, badEnabled, badValue, badSteps];
}

async function main(): Promise<void> {
  const baseUrl = process.argv[2];
  if (!baseUrl) throw new Error("Usage: values31.js <base-url>");
  const client = new ApiClient(baseUrl, { fetch: (input, init) => fetch(input, init) });
  const shared = { state: "approved" as const, code: "A" as const, enabled: true as const };
  const cases: SampleValue[] = [
    { ...shared, value: 42, extra: { nested: [1, true, null, "x"], empty: {} }, steps: [true, "first"] },
    { ...shared, value: "0042", extra: ["raw", 7, false, null], steps: ["second", false] },
    { ...shared, value: null, extra: "plain", steps: [] }
  ];

  for (const body of cases) {
    const echoed = await client.echoValue(body);
    if (echoed.value !== body.value || echoed.state !== "approved" || echoed.code !== "A" ||
        echoed.enabled !== true || JSON.stringify(echoed.extra) !== JSON.stringify(body.extra) ||
        JSON.stringify(echoed.steps) !== JSON.stringify(body.steps)) {
      throw new Error(`echo mismatch for ${String(body.value)}`);
    }
  }

  void checkCompileOnlyErrors;
  console.log("VALUES31_SDK_TYPESCRIPT_PASS");
}

void main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
