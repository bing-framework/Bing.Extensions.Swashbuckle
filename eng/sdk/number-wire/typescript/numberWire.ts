/** Exact JSON number wire adapter for NSwag's internal string DTO generation view. */
export interface NumberPlan {
  version: number;
  contract: string;
  sourceSha256: string;
  mappingSha256: string;
  viewSha256: string;
  schemas: Record<string, Schema>;
  operations: { method: string; path: string; pathParameters?: string[]; requestSchema: string | null; requestRequired?: boolean; responses: Record<string, string | null> }[];
  budgets: { maxBodyBytes: number; maxDepth: number; maxTokens: number; maxNumberChars: number; maxExponent: number };
}
interface BranchLayout {
  properties?: Record<string, string>;
  required?: string[];
  requiredRequest?: string[];
  requiredResponse?: string[];
  omitRequest?: string[];
  omitResponse?: string[];
  additionalProperties?: string;
}
interface Discriminator {
  propertyName: string;
  mapping: Record<string, BranchLayout>;
}
interface Schema {
  kind?: "int64" | "uint64" | "decimal";
  nullable: boolean;
  ref?: string;
  type?: string;
  properties?: Record<string, string>;
  required?: string[];
  requiredRequest?: string[];
  requiredResponse?: string[];
  omitRequest?: string[];
  omitResponse?: string[];
  items?: string;
  additionalProperties?: string;
  discriminator?: Discriminator;
  minimum?: string;
  maximum?: string;
  exclusiveMinimum?: boolean;
  exclusiveMaximum?: boolean;
  multipleOf?: string;
  enum?: (string | null)[];
}
interface Value {
  type: "object" | "array" | "string" | "number" | "null" | "literal";
  raw: string;
  text?: string;
  members?: { key: string; rawKey: string; value: Value }[];
  entries?: Value[];
}
interface Exact { coefficient: bigint; exponent: number }
type Limits = NumberPlan["budgets"];
const defaults: Limits = { maxBodyBytes: 1048576, maxDepth: 64, maxTokens: 100000, maxNumberChars: 256, maxExponent: 256 };
const own = (value: object, key: string): boolean => Object.prototype.hasOwnProperty.call(value, key);

export class NumberWireError extends Error {
  constructor(message: string) { super(message); this.name = "NumberWireError"; }
}
function reject(message: string): never { throw new NumberWireError(message); }
function limits(plan: NumberPlan): Limits {
  if ((plan.version !== 1 && plan.version !== 2) || plan.contract !== "original-number-wire-client-adapter") reject("Unsupported number wire plan");
  for (const key of Object.keys(defaults) as (keyof Limits)[])
    if (!Number.isInteger(plan.budgets?.[key]) || plan.budgets[key] < 1 || plan.budgets[key] > defaults[key])
      reject("Plan budgets must be positive and cannot exceed the runtime ceilings: " + key);
  return plan.budgets;
}
function exact(text: string, budget: Limits): Exact {
  if (text.length > budget.maxNumberChars) reject("Number token exceeds the character budget");
  const match = /^(-?)(0|[1-9][0-9]*)(?:\.([0-9]+))?(?:[eE]([+-]?[0-9]+))?$(?![\s\S])/.exec(text);
  if (!match) reject("Expected JSON numeric text without whitespace: " + text.slice(0, 80));
  const exponentText = match[4] ?? "0";
  const exponentValue = BigInt(exponentText);
  if (exponentValue < -BigInt(budget.maxExponent) || exponentValue > BigInt(budget.maxExponent))
    reject("Numeric exponent exceeds the budget");
  let exponent = Number(exponentValue) - (match[3]?.length ?? 0);
  let coefficient = BigInt(match[1] + match[2] + (match[3] ?? ""));
  if (coefficient === 0n) return { coefficient: 0n, exponent: 0 };
  while (coefficient % 10n === 0n) { coefficient /= 10n; exponent++; }
  return { coefficient, exponent };
}
function pow10(exponent: number): bigint {
  // Both operands have already passed the token/exponent ceilings before allocation.
  if (exponent < 0 || exponent > 1024) reject("Arithmetic exponent exceeds the budget");
  return 10n ** BigInt(exponent);
}
function compare(left: Exact, right: Exact): number {
  const exponent = Math.min(left.exponent, right.exponent);
  const a = left.coefficient * pow10(left.exponent - exponent);
  const b = right.coefficient * pow10(right.exponent - exponent);
  return a === b ? 0 : a < b ? -1 : 1;
}
function canonical(value: Exact): string {
  if (value.coefficient === 0n) return "0";
  const sign = value.coefficient < 0n ? "-" : "";
  const digits = (value.coefficient < 0n ? -value.coefficient : value.coefficient).toString();
  if (value.exponent >= 0) return sign + digits + "0".repeat(value.exponent);
  const point = digits.length + value.exponent;
  return sign + (point > 0 ? digits.slice(0, point) + "." + digits.slice(point) : "0." + "0".repeat(-point) + digits);
}
function validate(text: string, schema: Schema, budget: Limits, at: string): string {
  const value = exact(text, budget);
  const bound = (token: string) => exact(token, budget);
  const maximum = schema.kind === "int64" ? "9223372036854775807" : schema.kind === "uint64" ? "18446744073709551615" : "79228162514264337593543950335";
  const minimum = schema.kind === "uint64" ? "0" : "-" + (schema.kind === "int64" ? "9223372036854775808" : maximum);
  if (compare(value, bound(minimum)) < 0 || compare(value, bound(maximum)) > 0) reject("Out-of-range " + schema.kind + " at " + at);
  if (schema.kind !== "decimal" && value.exponent < 0) reject("Expected integral value at " + at);
  if (schema.kind === "decimal") {
    const coefficient = value.coefficient < 0n ? -value.coefficient : value.coefficient;
    if (value.exponent < -28 || coefficient * pow10(Math.max(0, value.exponent)) > 79228162514264337593543950335n)
      reject("Value is not exactly representable by System.Decimal at " + at);
  }
  if (schema.minimum !== undefined) {
    const relation = compare(value, bound(schema.minimum));
    if (relation < 0 || (relation === 0 && schema.exclusiveMinimum)) reject("minimum violated at " + at);
  }
  if (schema.maximum !== undefined) {
    const relation = compare(value, bound(schema.maximum));
    if (relation > 0 || (relation === 0 && schema.exclusiveMaximum)) reject("maximum violated at " + at);
  }
  if (schema.multipleOf !== undefined) {
    const divisor = bound(schema.multipleOf);
    const exponent = Math.min(value.exponent, divisor.exponent);
    if (divisor.coefficient <= 0n || (value.coefficient * pow10(value.exponent - exponent)) %
        (divisor.coefficient * pow10(divisor.exponent - exponent)) !== 0n) reject("multipleOf violated at " + at);
  }
  if (schema.enum && !schema.enum.some(item => item !== null && compare(value, bound(item)) === 0)) reject("enum violated at " + at);
  return canonical(value);
}

class Lexer {
  private index = 0;
  private tokens = 0;
  constructor(private readonly source: string, private readonly budget: Limits) {}
  parse(): Value {
    if (new TextEncoder().encode(this.source).byteLength > this.budget.maxBodyBytes) reject("JSON body exceeds the byte budget");
    const value = this.value(0);
    this.space();
    if (this.index !== this.source.length) reject("Trailing JSON data");
    return value;
  }
  private space(): void { while (/[\x20\t\r\n]/.test(this.source[this.index] ?? "x")) this.index++; }
  private string(): { raw: string; text: string } {
    const start = this.index++;
    while (this.index < this.source.length) {
      const character = this.source[this.index++];
      if (character === '"') {
        const raw = this.source.slice(start, this.index);
        // Only complete STRING tokens reach JSON.parse. Number tokens never do.
        try { return { raw, text: JSON.parse(raw) as string }; } catch { reject("Invalid JSON string escape"); }
      }
      if (character.charCodeAt(0) < 0x20) reject("Control character in JSON string");
      if (character === "\\") {
        if (this.index >= this.source.length) reject("Unterminated JSON escape");
        this.index++; // JSON.parse below validates the escape including all four Unicode digits.
      }
    }
    return reject("Unterminated JSON string");
  }
  private value(depth: number): Value {
    if (depth > this.budget.maxDepth || ++this.tokens > this.budget.maxTokens) reject("JSON depth/token budget exceeded");
    this.space();
    const start = this.index;
    const character = this.source[this.index];
    if (character === '"') { const entry = this.string(); return { type: "string", raw: entry.raw, text: entry.text }; }
    if (character === "{") {
      this.index++; this.space();
      const members: NonNullable<Value["members"]> = [];
      const seen = new Set<string>();
      if (this.source[this.index] !== "}") for (;;) {
        this.space();
        if (this.source[this.index] !== '"') reject("Expected object property name");
        if (++this.tokens > this.budget.maxTokens) reject("JSON token budget exceeded");
        const key = this.string();
        if (seen.has(key.text)) reject("Duplicate JSON key: " + key.text);
        seen.add(key.text); this.space();
        if (this.source[this.index++] !== ":") reject("Expected ':'");
        members.push({ key: key.text, rawKey: key.raw, value: this.value(depth + 1) }); this.space();
        if (this.source[this.index] !== ",") break;
        this.index++;
      }
      if (this.source[this.index++] !== "}") reject("Expected '}'");
      return { type: "object", members, raw: this.source.slice(start, this.index) };
    }
    if (character === "[") {
      this.index++; this.space();
      const entries: Value[] = [];
      if (this.source[this.index] !== "]") for (;;) {
        entries.push(this.value(depth + 1)); this.space();
        if (this.source[this.index] !== ",") break;
        this.index++;
      }
      if (this.source[this.index++] !== "]") reject("Expected ']' ");
      return { type: "array", entries, raw: this.source.slice(start, this.index) };
    }
    for (const literal of ["true", "false", "null"]) if (this.source.startsWith(literal, this.index)) {
      this.index += literal.length;
      return { type: literal === "null" ? "null" : "literal", raw: literal };
    }
    while (this.index < this.source.length && !/[\x20\t\r\n,\]}]/.test(this.source[this.index])) this.index++;
    const raw = this.source.slice(start, this.index);
    exact(raw, this.budget); // Validates JSON numeric grammar and budgets without Number conversion.
    return { type: "number", raw };
  }
}

export function rewriteJson(source: string, plan: NumberPlan, schemaPointer: string, direction: "request" | "response"): string {
  const budget = limits(plan);
  const value = new Lexer(source, budget).parse();
  function walk(entry: Value, pointer: string | undefined, depth: number, at: string): string {
    if (depth > budget.maxDepth) reject("Schema/reference depth budget exceeded");
    if (!pointer || !own(plan.schemas, pointer)) return entry.raw;
    const schema = plan.schemas[pointer];
    if (schema.ref) return walk(entry, schema.ref, depth + 1, at);
    if (entry.type === "null") {
      if (!schema.nullable || (schema.enum && !schema.enum.includes(null))) reject("Non-nullable or enum null at " + at);
      return "null";
    }
    if (schema.kind) {
      if (entry.type !== (direction === "request" ? "string" : "number")) reject("Selected " + direction + " leaf requires a " + (direction === "request" ? "string" : "number") + " token at " + at);
      const result = validate(direction === "request" ? entry.text! : entry.raw, schema, budget, at);
      return direction === "request" ? result : JSON.stringify(result);
    }
    if (schema.type === "object") {
      if (entry.type !== "object") reject("Expected object at " + at);
      const members = entry.members!;
      const union = schema.properties ?? {};
      let properties = union;
      let additional = schema.additionalProperties;
      let required = (direction === "request" ? schema.requiredRequest : schema.requiredResponse) ?? schema.required ?? [];
      let omitted = (direction === "request" ? schema.omitRequest : schema.omitResponse) ?? [];
      let tag: string | undefined;
      if (schema.discriminator) {
        const discriminator = schema.discriminator;
        tag = discriminator.propertyName;
        const tagged = members.find(member => member.key === tag);
        if (!tagged) reject("Missing discriminator property at " + at + "/" + tag);
        const token = tagged.value;
        if (token.type !== "string") reject("Discriminator property must be a string token at " + at + "/" + tag);
        const label = token.text!;
        if (!own(discriminator.mapping, label)) reject("Unknown discriminator value at " + at + "/" + tag);
        const branch = discriminator.mapping[label];
        properties = branch.properties ?? {};
        additional = branch.additionalProperties ?? schema.additionalProperties;
        required = (direction === "request" ? branch.requiredRequest : branch.requiredResponse) ?? branch.required ?? [];
        omitted = (direction === "request" ? branch.omitRequest : branch.omitResponse) ?? [];
      }
      for (const name of required) if (!members.some(member => member.key === name)) reject("Missing required property at " + at + "/" + name);
      const parts: string[] = [];
      for (const member of members) {
        if (tag !== undefined && member.key === tag) { parts.push(member.rawKey + ":" + member.value.raw); continue; }
        if (omitted.includes(member.key)) continue;
        if (tag !== undefined && !own(properties, member.key) && own(union, member.key)) {
          if (direction === "request" && member.value.type === "null") continue;
          reject("Property belongs to another discriminator branch at " + at + "/" + member.key);
        }
        parts.push(member.rawKey + ":" + walk(member.value,
          own(properties, member.key) ? properties[member.key] : additional,
          depth + 1, at + "/" + member.key));
      }
      return "{" + parts.join(",") + "}";
    }
    if (schema.type === "array") {
      if (entry.type !== "array") reject("Expected array at " + at);
      return "[" + entry.entries!.map((element, index) => walk(element, schema.items, depth + 1, at + "/" + index)).join(",") + "]";
    }
    return reject("Unsupported plan schema at " + pointer);
  }
  const result = walk(value, schemaPointer, 0, "$");
  if (new TextEncoder().encode(result).byteLength > budget.maxBodyBytes) reject("Rewritten JSON body exceeds the byte budget");
  return result;
}

export type FetchLike = (input: RequestInfo | URL, init?: RequestInit) => Promise<Response>;
type Operation = NumberPlan["operations"][number];
interface Route { operation: Operation; segments: (string | null)[]; names: string[]; template: boolean }
// Each whole segment is decoded exactly once. Plan paths, the visible raw URL
// path and URL.pathname all go through these same rules, so raw Unicode and a
// single layer of percent encoding compare as the same decoded segment.
const forbiddenSegment = /[\p{White_Space}\p{Cc}\p{Cs}\uFEFF]/u;
const literalShape = /^[A-Za-z0-9._~!$&'()*+,;=:@\u0080-\u{10FFFF}-]*$/u;
const valueShape = /^[A-Za-z0-9._~\u0080-\u{10FFFF}-]+$/u;
const templateName = /^\{([A-Za-z0-9_~-]+)\}$(?![\s\S])/;
function decodeSegment(segment: string): string {
  try { return decodeURIComponent(segment); }
  catch { return reject("Invalid percent encoding in an application path segment"); }
}
function literalSegment(segment: string): string {
  const decoded = decodeSegment(segment);
  if (decoded === "." || decoded === ".." || !literalShape.test(decoded) || forbiddenSegment.test(decoded))
    reject("Application paths require unambiguous segments without traversal, spaces, controls or separators");
  return decoded;
}
function valueSegment(segment: string): boolean { return valueShape.test(segment); }
function pathSegments(path: string): { segments: (string | null)[]; names: string[] } {
  if (typeof path !== "string" || !path.startsWith("/") || path.includes("//")) reject("Unambiguous absolute application paths are required");
  const names: string[] = [];
  const segments = path.slice(1).split("/").map(segment => {
    if (segment.includes("{") || segment.includes("}")) {
      const match = templateName.exec(segment);
      if (!match || names.includes(match[1])) reject("Use distinct whole-segment path template parameters");
      names.push(match[1]);
      return null;
    }
    return literalSegment(segment);
  });
  return { segments, names };
}
function requestSegments(path: string): string[] {
  if (!path.startsWith("/") || path.includes("//")) reject("Unambiguous absolute application paths are required");
  return path.slice(1).split("/").map(literalSegment);
}
function plannedRoutes(plan: NumberPlan): Route[] {
  const routes: Route[] = [];
  const identities = new Set<string>();
  for (const operation of plan.operations) {
    if (!["GET", "PUT", "POST", "DELETE", "OPTIONS", "HEAD", "PATCH", "TRACE"].includes(operation.method)) reject("Unsupported operation method in number wire plan");
    const { segments, names } = pathSegments(operation.path);
    const metadata = operation.pathParameters;
    if ((names.length === 0 && metadata != null && (!Array.isArray(metadata) || metadata.length !== 0)) ||
        (names.length > 0 && (!Array.isArray(metadata) || metadata.length !== names.length || names.some((name, index) => name !== metadata[index]))))
      reject("Plan pathParameters must match distinct whole-segment template parameters");
    const identity = operation.method + " " + JSON.stringify(segments);
    if (identities.has(identity)) reject("Duplicate operation method/path identity");
    identities.add(identity);
    const route = { operation, segments, names, template: names.length > 0 };
    for (const other of routes.filter(entry => entry.template && route.template)) {
      if (other.segments.length === segments.length && other.segments.every((segment, index) => segment === segments[index]) &&
          other.names.some((name, index) => name !== names[index]))
        reject("Identical template hierarchies cannot use different parameter names");
      if (other.operation.method === operation.method && other.segments.length === segments.length && other.segments.every((left, index) => {
        const right = segments[index];
        return left === null ? right === null || valueSegment(right) : right === null ? valueSegment(left) : left === right;
      })) reject("Overlapping operation path templates");
    }
    routes.push(route);
  }
  return routes;
}
function routeOperation(routes: Route[], rawUrl: string, url: URL, method: string): Operation {
  const match = /^https?:\/\/[^/?#]+(\/[^?#]*)?(?:\?[^#]*)?$(?![\s\S])/i.exec(rawUrl);
  if (!match) reject("An unambiguous HTTP application URL without fragments is required");
  const segments = requestSegments(match[1] ?? "/");
  const normalized = requestSegments(url.pathname);
  if (normalized.length !== segments.length || normalized.some((segment, index) => segment !== segments[index]))
    reject("Application paths must not change during URL normalization");
  // A concrete path claims the path for every method, including undeclared methods.
  const concrete = routes.filter(route => !route.template && route.segments.length === segments.length &&
    route.segments.every((segment, index) => segment === segments[index]));
  const candidates = concrete.length > 0 ? concrete : routes.filter(route => route.template && route.segments.length === segments.length && route.segments.every((segment, index) =>
    segment === null ? valueSegment(segments[index]) : segment === segments[index]));
  return candidates.find(route => route.operation.method === method)?.operation ?? reject("Request method/full application path is not declared in the number wire plan");
}
function aborted(signal: AbortSignal | null | undefined): void {
  if (signal?.aborted) throw signal.reason ?? new DOMException("The operation was aborted", "AbortError");
}
function jsonMedia(headers: Headers, direction: string): void {
  const parts = (headers.get("content-type") ?? "").split(";");
  if (parts[0].trim().toLowerCase() !== "application/json") reject("Affected " + direction + " must use application/json");
  const charset = parts.slice(1).map(part => part.trim()).find(part => /^charset\s*=/i.test(part));
  if (charset && charset.slice(charset.indexOf("=") + 1).trim().replace(/^"|"$/g, "").toLowerCase() !== "utf-8")
    reject("Affected " + direction + " must use UTF-8");
}
async function readResponse(response: Response, budget: Limits, signal: AbortSignal | null | undefined): Promise<string> {
  if (Number(response.headers.get("content-length")) > budget.maxBodyBytes) {
    await response.body?.cancel(); reject("JSON body exceeds the byte budget");
  }
  if (!response.body) return "";
  const reader = response.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;
  const abort = () => { void reader.cancel(signal?.reason); };
  signal?.addEventListener("abort", abort, { once: true });
  try {
    for (;;) {
      aborted(signal);
      const part = await reader.read();
      aborted(signal);
      if (part.done) break;
      total += part.value.byteLength;
      if (total > budget.maxBodyBytes) reject("JSON body exceeds the byte budget");
      chunks.push(part.value);
    }
    const bytes = new Uint8Array(total);
    let offset = 0;
    for (const part of chunks) { bytes.set(part, offset); offset += part.byteLength; }
    try { return new TextDecoder("utf-8", { fatal: true }).decode(bytes); }
    catch { return reject("Invalid UTF-8 JSON body"); }
  } catch (error) {
    await reader.cancel().catch(() => undefined);
    throw error;
  } finally {
    signal?.removeEventListener("abort", abort);
    reader.releaseLock();
  }
}

/** Pass the result to `new GeneratedClient(baseUrl, { fetch: createNumberFetch(plan, innerFetch) })`. */
export function createNumberFetch(plan: NumberPlan, innerFetch: FetchLike = fetch): FetchLike {
  const budget = limits(plan);
  const routes = plannedRoutes(plan);
  return async (input, init) => {
    const request = typeof Request !== "undefined" && input instanceof Request ? input : undefined;
    const rawUrl = request ? request.url : String(input);
    let url: URL;
    try { url = new URL(rawUrl); } catch { return reject("An unambiguous HTTP application URL without fragments is required"); }
    const method = (init?.method ?? request?.method ?? "GET").toUpperCase();
    const operation = routeOperation(routes, rawUrl, url, method);
    const signal = init?.signal ?? request?.signal;
    aborted(signal);
    let options = init;
    const absentBody = init?.body == null && !request?.body;
    if (operation.requestSchema && !(absentBody && operation.requestRequired === false)) {
      if (typeof init?.body !== "string") reject("Affected generated requests require an explicit JSON string body");
      const headers = new Headers(init.headers ?? request?.headers);
      jsonMedia(headers, "request");
      const body = rewriteJson(init.body, plan, operation.requestSchema, "request");
      headers.delete("content-length"); headers.delete("content-encoding");
      options = { ...init, body, headers };
    }
    aborted(signal);
    const response = await innerFetch(input, options);
    const key = String(response.status);
    const pointer = own(operation.responses, key) ? operation.responses[key] : operation.responses.default;
    if (!pointer) return response; // Undeclared errors remain raw for the generated exception boundary.
    try {
      jsonMedia(response.headers, "response");
      const body = rewriteJson(await readResponse(response, budget, signal), plan, pointer, "response");
      aborted(signal);
      const headers = new Headers(response.headers);
      headers.delete("content-length"); headers.delete("content-encoding");
      return new Response(body, { status: response.status, statusText: response.statusText, headers });
    } catch (error) {
      if (!response.bodyUsed) await response.body?.cancel().catch(() => undefined);
      throw error;
    }
  };
}
