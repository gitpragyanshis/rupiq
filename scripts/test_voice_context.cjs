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
    WebSocket: Socket, URL, location: { href: "https://localhost/" }, clearTimeout, setTimeout: () => 1,
    document: { querySelector: () => null, querySelectorAll: () => [], addEventListener() {} }
});
const call = new Call();
const elements = {};
call.querySelector = key => elements[key] ??= {
    dataset: {}, options: [], replaceChildren() {}, showModal() {}, style: { removeProperty() {} }
};
call.bind();
const thread = randomUUID(), receipt = randomUUID();
const chat = [{ question: "How much I spent last month?", answer: "₹123.45", language: "en-IN" }];
let latestPrompt;
const callback = {
    async invokeMethodAsync(method, id, entry, prompt) {
        latestPrompt = prompt;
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
window.rupiqOpenCall(call, callback, thread, chat.slice(), null);
const shopping = start();
shopping.receive("question", "I want a tent");
shopping.receive("shopping", JSON.stringify({product: "tent", plan: {options: ["2 person", "4 person"]}}));
shopping.receive("answer", "How many people?");
shopping.receive("completed", "en-IN");
assert.equal(latestPrompt.plan.options[1], "4 person");
assert.equal(chat.at(-1).smartBuy, true);
assert.equal(start().payload.history.at(-1).answer, "How many people?");
window.rupiqOpenCall(call, callback, randomUUID(), [], null);
const fresh = start();
assert.notEqual(fresh.payload.threadId, thread);
assert.equal(fresh.payload.receiptId, null);
assert.deepEqual(fresh.payload.history, []);
console.log("Shared call history, receipt, interruption, reopening and new thread passed.");
const track = { enabled: true };
const label = { textContent: "Mute" };
call.stream = { getAudioTracks: () => [track] };
call.mute.querySelector = selector => selector === "span" ? label : null;
call.mute.setAttribute = (name, value) => call.mute[name] = value;
for (const muted of [true, false]) {
    call.mute.onclick();
    assert.equal(track.enabled, !muted);
    assert.equal(call.state, muted ? "muted" : "listening");
    assert.equal(label.textContent, muted ? "Unmute" : "Mute");
    assert.equal(call.mute["aria-pressed"], String(muted));
    assert.equal(call.mute.textContent, undefined);
}
console.log("Mute and unmute controls passed.");
