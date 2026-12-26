import {
  ApiClient,
  EmailNotice,
  Notice,
  SmsNotice
} from "../../artifacts/native-openapi/sdk-values/typescript/Notices31";
import * as Dispatch from "../../artifacts/native-openapi/sdk-values/typescript/Dispatch31";

declare const process: { argv: string[]; exitCode: number };

type Equal<A, B> = (<T>() => T extends A ? 1 : 2) extends (<T>() => T extends B ? 1 : 2) ? true : false;
type Expect<T extends true> = T;

type _EmailIsNotice = Expect<Equal<EmailNotice extends Notice ? true : false, true>>;
type _SmsIsNotice = Expect<Equal<SmsNotice extends Notice ? true : false, true>>;
type _Receipt = Expect<Equal<SmsNotice["Receipt"], number | string | null>>;
type ResponseNotice = Awaited<ReturnType<Dispatch.ApiClient["getNotice"]>>;
type _Notice = Expect<Equal<ResponseNotice, Dispatch.EmailNotice | Dispatch.SmsNotice>>;
type _Batch = Expect<Equal<Awaited<ReturnType<Dispatch.ApiClient["getNotices"]>>, ResponseNotice[]>>;
type _PageItem = Expect<Equal<Dispatch.NoticePage["Items"][number], ResponseNotice>>;
type _Latest = Expect<Equal<Dispatch.NoticePage["Summary"]["Latest"], ResponseNotice>>;
type _Request = Expect<Equal<Parameters<Dispatch.ApiClient["echoNotice"]>[0], ResponseNotice>>;

function noticeText(notice: ResponseNotice): string {
  switch (notice.Kind) {
    case "email": return notice.Subject;
    case "sms": return notice.Number;
    default: { const exhaustive: never = notice; return exhaustive; }
  }
}

function checkCompileOnlyErrors(client: ApiClient): void {
  const notice: Notice = { Id: 1, Kind: "notice" };
  const email: EmailNotice = { Id: 2, Kind: "email", Subject: "hello" };
  const sms: SmsNotice = { Id: 3, Kind: "sms", Number: "10086", Receipt: "0042" };
  const asNotice: Notice = email;
  // @ts-expect-error Notice 缺少必填 Id
  const missingId: Notice = { Kind: "notice" };
  // @ts-expect-error Notice 缺少必填 Kind
  const missingKind: Notice = { Id: 1 };
  // @ts-expect-error EmailNotice 缺少必填 Subject
  const missingSubject: EmailNotice = { Id: 2, Kind: "email" };
  // @ts-expect-error SmsNotice 缺少必填 Number
  const missingNumber: SmsNotice = { Id: 3, Kind: "sms", Receipt: "0042" };
  // @ts-expect-error SmsNotice 缺少必填 Receipt
  const missingReceipt: SmsNotice = { Id: 3, Kind: "sms", Number: "10086" };
  // @ts-expect-error Receipt 不接受 boolean
  const badReceipt: SmsNotice = { ...sms, Receipt: true };
  // @ts-expect-error echoEmail 拒绝缺少必填字段的参数
  client.echoEmail({ Id: 2, Kind: "email" });
  // @ts-expect-error echoSms 拒绝缺少必填字段的参数
  client.echoSms({ Id: 3, Kind: "sms", Number: "10086" });
  void [notice, missingId, missingKind, missingSubject, missingNumber, missingReceipt, badReceipt, asNotice];
}

async function main(): Promise<void> {
  const baseUrl = process.argv[2];
  if (!baseUrl) throw new Error("Usage: notices31.js <base-url>");
  const client = new ApiClient(baseUrl, { fetch: (input, init) => fetch(input, init) });

  const email: EmailNotice = { Id: 11, Kind: "email", Subject: "hello" };
  const echoedEmail = await client.echoEmail(email);
  if (echoedEmail.Id !== 11 || echoedEmail.Kind !== "email" || echoedEmail.Subject !== "hello") {
    throw new Error("echoEmail mismatch");
  }

  const sms: SmsNotice = { Id: 12, Kind: "sms", Number: "10086", Receipt: "0042" };
  const echoedSms = await client.echoSms(sms);
  if (echoedSms.Id !== 12 || echoedSms.Kind !== "sms" || echoedSms.Number !== "10086" || echoedSms.Receipt !== "0042") {
    throw new Error("echoSms mismatch");
  }

  let sent = 0;
  const dispatch = new Dispatch.ApiClient(baseUrl, { fetch: (input, init) => {
    sent++;
    return fetch(input, init);
  } });
  const mail = await dispatch.getNotice("email");
  const text = await dispatch.getNotice("sms");
  if (!(mail instanceof Dispatch.EmailNotice) || mail.Id !== 41 || noticeText(mail) !== "欢迎" ||
      !(text instanceof Dispatch.SmsNotice) || text.Id !== 42 || noticeText(text) !== "0042") {
    throw new Error("getNotice did not deserialize the mapped subtype");
  }
  for (const kind of ["missing", "unknown", "EmailNotice"]) {
    try { await dispatch.getNotice(kind); }
    catch (error) {
      if (error instanceof TypeError && error.message.includes("Kind")) continue;
      throw error;
    }
    throw new Error(`Invalid discriminator accepted: ${kind}`);
  }

  const batch = await dispatch.getNotices("mixed");
  if (!(batch[0] instanceof Dispatch.EmailNotice) || noticeText(batch[0]) !== "欢迎" ||
      !(batch[1] instanceof Dispatch.SmsNotice) || noticeText(batch[1]) !== "0042" ||
      (await dispatch.getNotices("empty")).length !== 0) {
    throw new Error("Notification array lost concrete types or empty result");
  }
  const page = await dispatch.getNoticePage("mixed");
  const summary = page.Summary;
  if (page.TotalCount !== 27 || !(page.Items[0] instanceof Dispatch.EmailNotice) ||
      !(page.Items[1] instanceof Dispatch.SmsNotice) || summary.Kind !== "feed" ||
      !(summary.Latest instanceof Dispatch.SmsNotice) || summary.History !== null ||
      !(summary.Previous?.Latest instanceof Dispatch.EmailNotice) ||
      !(summary.Previous.History?.[1] instanceof Dispatch.SmsNotice) || "Previous" in summary.Previous) {
    throw new Error("Nested notification or pagination metadata changed");
  }
  for (const request of [() => dispatch.getNotices("unknown"), () => dispatch.getNoticePage("unknown"),
                         () => dispatch.getNoticePage("missing")]) {
    try { await request(); }
    catch (error) {
      if (error instanceof TypeError && error.message.includes("Kind")) continue;
      throw error;
    }
    throw new Error("Invalid nested discriminator accepted");
  }

  const outboundMail = Object.assign(new Dispatch.EmailNotice(), { Id: 51, Subject: "提醒" });
  const outboundSms = Object.assign(new Dispatch.SmsNotice(), { Id: 52, Number: "0052" });
  const echoed = await dispatch.echoNotice(outboundMail);
  const mixed = await dispatch.echoNotices([outboundMail, outboundSms]);
  if (!(echoed instanceof Dispatch.EmailNotice) || echoed.Subject !== "提醒" || echoed.Id !== 51 ||
      !(mixed[0] instanceof Dispatch.EmailNotice) || !(mixed[1] instanceof Dispatch.SmsNotice) ||
      mixed[1].Number !== "0052" || (await dispatch.echoNotices([])).length !== 0) {
    throw new Error("Polymorphic request lost a mapped tag or subtype field");
  }
  const plain: Dispatch.SmsNotice = { Id: 53, Kind: "sms", Number: "0053" };
  summary.Previous.Latest = plain;
  Object.freeze(summary.Previous);
  const echoedPage = await dispatch.echoNoticePage(page);
  if (echoedPage.Summary.Kind !== "feed" || echoedPage.Summary.History !== null ||
      !(echoedPage.Summary.Previous?.Latest instanceof Dispatch.SmsNotice) ||
      echoedPage.Summary.Previous.Latest.Number !== "0053" || summary.Previous.Latest !== plain) {
    throw new Error("Nested request changed the caller's data or lost a field");
  }

  const before = sent;
  const conflict = Object.assign(new Dispatch.EmailNotice(), { Id: 54, Subject: "错配", Kind: "sms" });
  for (const request of [
    () => dispatch.echoNotice(conflict),
    () => dispatch.echoNotice({ Id: 55, Subject: "missing" } as Dispatch.EmailNotice),
    () => dispatch.echoNotices([outboundMail, { ...plain, Kind: "push" } as unknown as Dispatch.Notice]),
    () => dispatch.echoNoticePage({ ...page, Summary: { ...summary, Previous: { Kind: "feed", Latest: conflict } } })
  ]) {
    try { await request(); }
    catch (error) {
      if (error instanceof TypeError && error.message.includes("Kind")) continue;
      throw error;
    }
    throw new Error("Invalid request discriminator accepted");
  }
  if (sent !== before) throw new Error("Invalid notification reached fetch");

  void checkCompileOnlyErrors;
  console.log("NOTICES31_SDK_TYPESCRIPT_PASS");
}

void main().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
