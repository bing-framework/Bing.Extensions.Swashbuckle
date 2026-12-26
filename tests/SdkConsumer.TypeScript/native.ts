import {
  ApiClient,
  FileParameter,
  Payment,
  PaymentCard,
  PaymentCash
} from "../../artifacts/native-openapi/sdk-3.1/typescript/native";

declare const process: { argv: string[]; exitCode: number };

type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
type Expect<T extends true> = T;

type CardPayment = Extract<Payment, { kind: "card" }>;
type CashPayment = Extract<Payment, { kind: "cash" }>;

type _CardFieldIsString = Expect<Equal<PaymentCard["lastFour"], string>>;
type _CashFieldIsString = Expect<Equal<PaymentCash["currency"], string>>;
type _CardNarrowsToLastFour = Expect<Equal<CardPayment["lastFour"], string>>;
type _CashNarrowsToCurrency = Expect<Equal<CashPayment["currency"], string>>;

function check(condition: unknown, message: string): asserts condition {
  if (!condition) throw new Error(message);
}

function checkCompileOnlyNarrowing(payment: Payment): void {
  if (payment.kind === "card") {
    const lastFourType: Expect<Equal<typeof payment.lastFour, string>> = true;
    void lastFourType;
  } else if (payment.kind === "cash") {
    const currencyType: Expect<Equal<typeof payment.currency, string>> = true;
    void currencyType;
  } else {
    const exhaustive: never = payment;
    void exhaustive;
  }
}

function checkCompileOnlyErrors(client: ApiClient, payment: Payment): void {
  // @ts-expect-error 必填文件参数不可省略
  client.uploadFile();

  // @ts-expect-error 无效支付分支不可比较
  if (payment.kind === "other") {
    void payment;
  }

  // @ts-expect-error 无效 card 分支缺少必填字段 lastFour
  const invalidCard: Payment = { kind: "card", currency: "CNY" };

  // @ts-expect-error 无效 cash 分支缺少必填字段 currency
  const invalidCash: Payment = { kind: "cash", lastFour: "1234" };

  // @ts-expect-error 无效 kind 不可构造支付方式
  const invalidKind: Payment = { kind: "other", lastFour: "1234" };

  void invalidCard;
  void invalidCash;
  void invalidKind;
}

function checkCardPayment(payment: Payment): void {
  if (payment.kind !== "card") throw new Error("Expected payment.kind to be card");
  const lastFourType: Expect<Equal<typeof payment.lastFour, string>> = true;
  void lastFourType;
  check(payment.lastFour === "1234", "Expected card lastFour to be 1234");
}

function checkCashPayment(payment: Payment): void {
  if (payment.kind !== "cash") throw new Error("Expected payment.kind to be cash");
  const currencyType: Expect<Equal<typeof payment.currency, string>> = true;
  void currencyType;
  check(payment.currency === "CNY", "Expected cash currency to be CNY");
}

async function main(): Promise<void> {
  const baseUrl = process.argv[2];
  check(baseUrl, "Usage: native.js <base-url>");

  let uploadStatus: number | undefined;
  let uploadResponseBody: string | undefined;
  const client = new ApiClient(baseUrl, {
    fetch: async (input, init) => {
      const response = await fetch(input, init);
      const url = input instanceof Request ? input.url : String(input);
      if (new URL(url).pathname === "/api/files") {
        uploadStatus = response.status;
        uploadResponseBody = await response.clone().text();
      }
      return response;
    }
  });

  const cardPage = await client.getOrder(42);
  const [cardOrder] = cardPage.items;
  check(cardOrder, "getOrder(42) returned no items");
  checkCardPayment(cardOrder.payment);

  const cashPage = await client.getOrder(43);
  const [cashOrder] = cashPage.items;
  check(cashOrder, "getOrder(43) returned no items");
  checkCashPayment(cashOrder.payment);

  const file: FileParameter = {
    data: new Blob(["abc"], { type: "text/plain" }),
    fileName: "abc.txt"
  };
  await client.uploadFile(file);
  check(uploadStatus === 200, "uploadFile did not return HTTP 200");
  check(uploadResponseBody === "3", "uploadFile did not upload 3 bytes");

  void checkCompileOnlyNarrowing;
  void checkCompileOnlyErrors;
  console.log("NATIVE_SDK_TYPESCRIPT_PASS");
}

void main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
