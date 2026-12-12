const attachmentLimit = 8 * 1024 * 1024;
const requestLimit = attachmentLimit + 256 * 1024;
const bodyLimit = 64 * 1024;
const dailyLimit = 30;
const day = 24 * 60 * 60 * 1000;
const fields = new Set(["id", "kind", "body", "attachment"]);
const pngNames = new Set(["Standard.png", "Omni.png", "Difference.png", "CPU.png"]);
const pngHeader = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];

function reply(code, status, receipt) {
  return Response.json({ status, ...(receipt ? { receipt } : {}) }, {
    status: code,
    headers: { "Cache-Control": "no-store" },
  });
}

async function readForm(request) {
  const contentType = request.headers.get("Content-Type") ?? "";
  if (!contentType.toLowerCase().startsWith("multipart/form-data;") || !request.body) {
    return { error: reply(400, "invalid") };
  }
  if (Number(request.headers.get("Content-Length")) > requestLimit) {
    return { error: reply(413, "too_large") };
  }
  const reader = request.body.getReader();
  const chunks = [];
  let size = 0;
  try {
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      size += value.byteLength;
      if (size > requestLimit) {
        await reader.cancel();
        return { error: reply(413, "too_large") };
      }
      chunks.push(value);
    }
    return { form: await new Response(new Blob(chunks), {
      headers: { "Content-Type": contentType },
    }).formData() };
  } catch {
    return { error: reply(400, "invalid") };
  } finally {
    reader.releaseLock();
  }
}

async function readReport(request) {
  const { form, error } = await readForm(request);
  if (error) return { error };
  const id = form.get("id");
  const kind = form.get("kind");
  const text = form.get("body");
  if ([...form.keys()].some(key => !fields.has(key)) ||
      ["id", "kind", "body"].some(key => form.getAll(key).length !== 1) ||
      typeof id !== "string" || !/^[0-9a-f]{64}$/.test(id) ||
      (kind !== "comparison" && kind !== "setup") ||
      typeof text !== "string" || !text.trim() || text.includes("\0") ||
      new TextEncoder().encode(text).byteLength > bodyLimit) {
    return { error: reply(400, "invalid") };
  }

  const files = form.getAll("attachment");
  let size = 0;
  const attachments = [];
  const names = new Set();
  for (const file of files) {
    if (typeof file === "string" || names.has(file.name)) return { error: reply(400, "invalid") };
    size += file.size;
    if (size > attachmentLimit) return { error: reply(413, "too_large") };
    if (file.name === "environment.json" && file.type === "application/json" && file.size <= 128 * 1024) {
      try {
        const environment = JSON.parse(await file.text());
        if (!environment || typeof environment !== "object" || Array.isArray(environment)) throw new Error();
      } catch {
        return { error: reply(400, "invalid") };
      }
    } else if (kind === "comparison" && pngNames.has(file.name) && file.type === "image/png") {
      const header = new Uint8Array(await file.slice(0, pngHeader.length).arrayBuffer());
      if (!pngHeader.every((value, index) => header[index] === value)) return { error: reply(400, "invalid") };
    } else {
      return { error: reply(400, "invalid") };
    }
    names.add(file.name);
    attachments.push({ filename: file.name, type: file.type, disposition: "attachment",
      content: await file.arrayBuffer() });
  }
  return { id, kind, text, attachments };
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.hostname !== "reports.alonecraft.com" || url.pathname !== "/v1/reports") return reply(404, "not_found");
    if (request.method !== "POST") return reply(405, "method");
    try {
      const key = request.headers.get("CF-Connecting-IP");
      if (!key) return reply(400, "invalid");
      if (!(await env.REPORT_LIMIT.limit({ key })).success) return reply(429, "rate_limited");
      return await env.INBOX.get(env.INBOX.idFromName("omni")).fetch(request);
    } catch {
      return reply(503, "unavailable");
    }
  },
};

// 受付の予約と日次上限を、全拠点で共通の SQLite ストレージに記録します。
export class ReportInbox {
  constructor(ctx, env) {
    this.storage = ctx.storage;
    this.env = env;
    this.storage.sql.exec("CREATE TABLE IF NOT EXISTS receipts (id TEXT PRIMARY KEY, at INTEGER, accepted INTEGER)");
  }

  async fetch(request) {
    const { id, kind, text, attachments, error } = await readReport(request);
    if (error) return error;
    const { EMAIL, REPORT_FROM, REPORT_TO } = this.env;
    if (!EMAIL || !REPORT_FROM || !REPORT_TO) return reply(503, "unavailable");
    const sql = this.storage.sql;
    const now = Date.now();
    const reservation = this.storage.transactionSync(() => {
      sql.exec("DELETE FROM receipts WHERE at < ?", now - 7 * day);
      const previous = [...sql.exec("SELECT accepted FROM receipts WHERE id = ?", id)][0];
      if (previous) return previous.accepted ? "accepted" : "unconfirmed";
      const since = Math.floor(now / day) * day;
      const [{ count }] = [...sql.exec("SELECT COUNT(*) AS count FROM receipts WHERE at >= ?", since)];
      if (count >= dailyLimit) return "rate_limited";
      sql.exec("INSERT INTO receipts VALUES (?, ?, 0)", id, now);
      return "reserved";
    });
    if (reservation === "accepted") return reply(202, reservation, id);
    if (reservation === "unconfirmed") return reply(409, reservation, id);
    if (reservation === "rate_limited") return reply(429, reservation);

    try {
      const label = kind === "setup" ? "Setup diagnostic" : "Rendering comparison";
      await EMAIL.send({
        to: REPORT_TO,
        from: REPORT_FROM,
        subject: `[Omni] ${label} (${id.slice(0, 12)})`,
        text: `Receipt: ${id}\n\n${text}`,
        attachments,
      });
      sql.exec("UPDATE receipts SET accepted = 1 WHERE id = ?", id);
      return reply(202, "accepted", id);
    } catch {
      // メールサービスへの引き渡しが完了した可能性があるため、受付を予約したままにします。
      return reply(503, "unconfirmed", id);
    }
  }
}
