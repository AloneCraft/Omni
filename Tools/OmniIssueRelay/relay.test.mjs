import assert from "node:assert/strict";
import { DatabaseSync } from "node:sqlite";
import { test } from "node:test";
import worker, { ReportInbox } from "./relay.mjs";

const testUrl = "https://reports.alonecraft.com/v1/reports";
const samplePng = Uint8Array.from(Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a7uQAAAAASUVORK5CYII=", "base64"));

function createRequest(id = "a", populate = () => {}, kind = "comparison") {
  const form = new FormData();
  form.set("id", id.length === 1 ? id.repeat(64) : id);
  form.set("kind", kind);
  form.set("body", "日本語のテスト報告");
  populate(form);
  return new Request(testUrl, {
    method: "POST",
    headers: { "CF-Connecting-IP": "192.0.2.1" },
    body: form,
  });
}

function createHarness({ send, rateAllowed = true } = {}) {
  const db = new DatabaseSync(":memory:");
  const messages = [];
  const env = {
    REPORT_FROM: "omni-reports@reports.alonecraft.com",
    REPORT_TO: "private@example.test",
    EMAIL: { send: async message => {
      messages.push(message);
      return send ? send(message) : { messageId: "email-id" };
    } },
    REPORT_LIMIT: { limit: async () => ({ success: rateAllowed }) },
  };
  const storage = {
    sql: { exec: (query, ...values) => db.prepare(query).all(...values) },
    transactionSync(action) {
      db.exec("BEGIN");
      try {
        const result = action();
        db.exec("COMMIT");
        return result;
      } catch (error) {
        db.exec("ROLLBACK");
        throw error;
      }
    },
  };
  const inbox = new ReportInbox({ storage }, env);
  env.INBOX = { idFromName: name => name, get: () => inbox };
  return { send: request => worker.fetch(request, env), messages };
}

test("preserves a Japanese body and sends only selected attachments to the configured recipient", async () => {
  const relay = createHarness();
  const response = await relay.send(createRequest("a", form => {
    form.append("attachment", new File([samplePng], "Difference.png", { type: "image/png" }));
  }));
  assert.equal(response.status, 202);
  assert.deepEqual(await response.json(), { status: "accepted", receipt: "a".repeat(64) });
  assert.equal(relay.messages.length, 1);
  assert.equal(relay.messages[0].to, "private@example.test");
  assert.match(relay.messages[0].text, /日本語のテスト報告/);
  assert.deepEqual(relay.messages[0].attachments.map(part => part.filename), ["Difference.png"]);
  assert.deepEqual(new Uint8Array(relay.messages[0].attachments[0].content), samplePng);
});

test("replaying a confirmed receipt returns acceptance and sends one email", async () => {
  const relay = createHarness();
  assert.equal((await relay.send(createRequest())).status, 202);
  assert.equal((await relay.send(createRequest())).status, 202);
  assert.equal(relay.messages.length, 1);
});

test("a concurrent repeat does not send again while the email result is unknown", async () => {
  let start;
  const started = new Promise(resolve => { start = resolve; });
  let finish;
  const sending = new Promise(resolve => { finish = resolve; });
  const relay = createHarness({ send: () => { start(); return sending; } });
  const first = relay.send(createRequest());
  await started;
  assert.equal((await relay.send(createRequest())).status, 409);
  finish({ messageId: "one" });
  assert.equal((await first).status, 202);
  assert.equal(relay.messages.length, 1);
});

test("an ambiguous mail provider failure retains the receipt and does not resend", async () => {
  const relay = createHarness({ send: () => { throw new Error("provider timeout"); } });
  assert.equal((await relay.send(createRequest())).status, 503);
  assert.equal((await relay.send(createRequest())).status, 409);
  assert.equal(relay.messages.length, 1);
});

test("supports setup diagnostics and rejects unexpected fields and disguised attachments", async () => {
  const relay = createHarness();
  const rejected = [
    createRequest("a", form => form.set("to", "other@example.test")),
    createRequest("b", form => form.append("attachment", new File(["text"], "Difference.png", { type: "image/png" }))),
    createRequest("c", form => form.append("attachment", new File([samplePng], "Source.png", { type: "image/png" }))),
    createRequest("d", form => form.append("attachment", new File([samplePng], "Difference.png", { type: "image/png" })), "setup"),
  ];
  for (const request of rejected) assert.equal((await relay.send(request)).status, 400);
  assert.equal(relay.messages.length, 0);
  assert.equal((await relay.send(createRequest("e", () => {}, "setup"))).status, 202);
});

test("rejects oversized requests and throttled sources before handoff", async () => {
  const relay = createHarness();
  const oversized = createRequest("a", form => {
    form.append("attachment", new File([new Uint8Array(9 * 1024 * 1024)], "Standard.png", { type: "image/png" }));
  });
  assert.equal((await relay.send(oversized)).status, 413);
  assert.equal(relay.messages.length, 0);
  assert.equal((await createHarness({ rateAllowed: false }).send(createRequest())).status, 429);
});

test("uses the daily quota across senders and permits idempotent lookup after hitting it", async () => {
  const relay = createHarness();
  const ids = Array.from({ length: 31 }, (_, i) => i.toString(16).padStart(64, "0"));
  for (const [index, id] of ids.entries()) {
    const response = await relay.send(createRequest(id));
    assert.equal(response.status, index < 30 ? 202 : 429);
  }
  assert.equal((await relay.send(createRequest(ids[0]))).status, 202);
  assert.equal(relay.messages.length, 30);
});
