const assert = require("node:assert/strict");
const vm = require("node:vm");
const fs = require("node:fs");

async function check(play, blocked) {
    let timer, dispose;
    const window = {};
    vm.runInNewContext(fs.readFileSync("src/Rupiq.Web/wwwroot/chat.js", "utf8"), {
        window, Blob, URL, AbortController, document: { body: {} },
        setTimeout(fn) { timer = fn; return 1; },
        clearTimeout() { timer = null; },
        MutationObserver: class {
            constructor(fn) { dispose = fn; }
            observe() {}
            disconnect() {}
        }
    });
    const player = Object.assign(new EventTarget(), { isConnected: true, play });
    const hint = { hidden: true };
    const stream = { arrayBuffer: async () => new ArrayBuffer(1) };
    const timeout = setTimeout(() => assert.fail("Composer still waiting for playback"), 500);
    await window.rupiqVoice.play(player, stream, hint);
    clearTimeout(timeout);
    assert.equal(hint.hidden, !blocked);
    timer();
    assert.match(hint.textContent, /Tap Play/);
    player.dispatchEvent(new Event("playing"));
    assert.equal(hint.hidden, true);
    assert.equal(timer, null);
    player.error = {};
    player.dispatchEvent(new Event("error"));
    assert.match(hint.textContent, /unavailable/);
    assert.equal(hint.hidden, false);
    player.isConnected = false;
    dispose();
}

Promise.all([
    check(() => new Promise(() => {}), false),
    check(() => Promise.reject(new Error("Autoplay blocked")), true)
]).then(() => console.log("Listen playback checks passed"));
