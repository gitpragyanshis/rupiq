// Run with node scripts/test_voice_context.cjs. No microphone or network required.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const { randomUUID } = require("node:crypto");
let Call;
class Socket {
    static OPEN = 1;
    readyState = 1;
    send(data) { this.payload = JSON.parse(data); }
    close() { this.readyState = 3; }
    receive(type, text) { this.onmessage({ data: JSON.stringify({ type, text }) }); }
}
const window = { addEventListener() {}, rupiqVoice: { preference: () => "auto" } };
vm.runInNewContext(fs.readFileSync("src/Rupiq.Web/wwwroot/voice-call.js", "utf8"), {
    window, HTMLElement: class {}, customElements: { define: (_, cls) => Call = cls },
    WebSocket: Socket, URL, location: { href: "https://localhost/" }, clearTimeout,
    document: { querySelectorAll: () => [], addEventListener() {} }
});
const call = new Call();
const elements = {};
call.querySelector = key => elements[key] ??= {
    dataset: {}, options: [], replaceChildren() {}, showModal() {}, style: { removeProperty() {} }
};
call.bind();
const thread = randomUUID(), receipt = randomUUID();
const chat = [{ question: "How much I spent last month?", answer: "₹123.45", language: "en-IN" }];
const callback = {
    async invokeMethodAsync(method, id, entry) {
        assert.equal(method, "RecordTurn");
        assert.equal(id, thread);
        chat.push(entry);
    }
};
function start() {
    call.beginTurn([]);
    const socket = call.turn.socket;
    socket.onopen();
    return socket;
}
window.rupiqOpenCall(call, callback, thread, chat.slice(), receipt);
const one = start();
assert.equal(one.payload.threadId, thread);
assert.equal(one.payload.receiptId, receipt);
assert.deepEqual(one.payload.history, chat);
one.receive("question", "On what I spent?");
one.receive("answer", "Dining ₹123.45");
one.receive("completed", "en-IN");
assert.equal(chat.length, 2);
assert.equal(chat[1].answer, "Dining ₹123.45");
const two = start(); // Interrupt playback, keep the completed response.
assert.deepEqual(two.payload.history, JSON.parse(JSON.stringify(chat)));
two.receive("question", "What about this month?");
two.receive("answer", "Incomplete");
call.cancelTurn();
assert.equal(chat.length, 2);
window.rupiqOpenCall(call, callback, thread, chat.slice(), receipt);
assert.equal(start().payload.history.length, 2);
window.rupiqOpenCall(call, callback, randomUUID(), [], null);
const fresh = start();
assert.notEqual(fresh.payload.threadId, thread);
assert.equal(fresh.payload.receiptId, null);
assert.deepEqual(fresh.payload.history, []);
console.log("Shared call history, receipt, interruption, reopening and new thread passed.");
