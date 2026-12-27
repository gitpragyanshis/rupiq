// Local voice activity detection keeps silence off the network. Each utterance owns
// one socket, so interrupting a reply also cancels its pending server work.
class RupiqCall extends HTMLElement {
    connectedCallback() {
        // Blazor inserts the custom element before its child controls.
        queueMicrotask(() => {
            if (this.isConnected) {
                this.bind();
            }
        });
    }

    bind() {
        this.dialog = this.querySelector("dialog");
        this.caption = this.querySelector("[data-caption]");
        this.log = this.querySelector("[data-log]");
        this.language = this.querySelector("select");
        this.openCall = (callback, threadId, history, receiptId) => {
            for (const audio of document.querySelectorAll("audio")) {
                audio.pause();
            }
            this.callback = callback;
            this.history = history;
            this.threadId = threadId;
            this.receiptId = receiptId;
            this.log.replaceChildren();
            this.querySelector("details").open = false;
            this.status("ready", "Talk to Rupiq", history.length ? "Continue where you left off in chat." : "Try “How much did I spend this month?”");
            const preference = window.rupiqVoice.preference();
            this.language.value = [...this.language.options].some(o => o.value === preference) ? preference : "auto";
            this.dialog.showModal();
        };
        this.querySelector("[data-start]").onclick = () => this.start();
        this.querySelector("[data-close]").onclick = () => this.dialog.close();
        this.querySelector("[data-end]").onclick = () => this.dialog.close();
        this.dialog.onclose = () => this.end();
        this.querySelector("[data-skip]").onclick = () => this.listen();
        this.mute = this.querySelector("[data-mute]");
        this.mute.onclick = () => {
            if (!this.stream) {
                return;
            }
            this.muted = !this.muted;
            this.stream.getAudioTracks()[0].enabled = !this.muted;
            this.mute.querySelector("span").textContent = this.muted ? "Unmute" : "Mute";
            this.mute.setAttribute("aria-pressed", String(this.muted));
            this.listen();
        };
        this.hide = () => {
            if (document.hidden && this.dialog.open) {
                this.dialog.close();
            }
        };
        document.addEventListener("visibilitychange", this.hide);
        window.addEventListener("pagehide", this.hide);
    }

    disconnectedCallback() {
        if (!this.dialog) {
            return;
        }
        document.removeEventListener("visibilitychange", this.hide);
        window.removeEventListener("pagehide", this.hide);
        this.end();
    }

    status(state, title, caption) {
        this.dialog.dataset.state = this.state = state;
        this.querySelector("h2").textContent = title;
        this.querySelector("[data-skip]").disabled = !["thinking", "speaking", "recording"].includes(state);
        if (caption !== undefined) {
            this.caption.textContent = caption;
        }
    }

    async start() {
        this.querySelector("[data-setup]").hidden = true;
        this.querySelector(".controls").hidden = false;
        this.mute.disabled = true;
        this.status("starting", "Connecting…", "Allow microphone access to start.");
        const session = this.session = {};
        try {
            const context = this.context = new AudioContext({ latencyHint: "interactive" });
            await context.resume();
            await context.audioWorklet.addModule(this.dataset.worklet);
            if (session !== this.session) {
                return;
            }
            const stream = await navigator.mediaDevices.getUserMedia({
                audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true, channelCount: 1 }
            });
            if (session !== this.session) {
                stream.getTracks().forEach(track => track.stop());
                return;
            }
            this.stream = stream;
            stream.getAudioTracks()[0].onended = () => this.end("Microphone disconnected.");
            this.capture = new AudioWorkletNode(context, "rupiq-capture");
            this.capture.port.onmessage = event => this.frame(event.data);
            context.createMediaStreamSource(stream).connect(this.capture);
            this.capture.connect(context.destination);
            this.mute.disabled = this.muted = false;
            this.mute.querySelector("span").textContent = "Mute";
            this.mute.setAttribute("aria-pressed", "false");
            this.noise = .004;
            this.expiry = setTimeout(() => this.end("Five-minute session finished. Start again to continue."), 300000);
            this.listen();
        } catch {
            if (session === this.session) {
                this.end("Allow microphone access and use HTTPS or localhost. You can also type in chat.");
            }
        }
    }

    cancelTurn() {
        const turn = this.turn;
        this.turn = null;
        if (turn) {
            clearTimeout(turn.timer);
            turn.socket.close();
            for (const node of turn.sources) {
                node.stop();
            }
        }
        this.preRoll = [];
        this.loud = 0;
        this.dialog.style.removeProperty("--level");
    }

    end(message) {
        this.session = null;
        clearTimeout(this.expiry);
        clearTimeout(this.idle);
        this.cancelTurn();
        if (this.capture) {
            this.capture.port.onmessage = null;
            this.capture.disconnect();
            this.capture = null;
        }
        this.stream?.getTracks().forEach(track => track.stop());
        this.stream = null;
        this.context?.close();
        this.context = null;
        this.querySelector("[data-setup]").hidden = false;
        this.querySelector(".controls").hidden = true;
        this.status("ready", "Voice paused", message || "");
    }

    listen(message) {
        this.cancelTurn();
        clearTimeout(this.idle);
        this.idle = setTimeout(() => this.end("Call ended after 45 seconds of inactivity."), 45000);
        if (this.muted) {
            this.status("muted", "Muted", "Unmute to continue.");
        } else {
            this.status("listening", "Listening…", message || "Ask a question about your spending.");
        }
    }

    frame(samples) {
        if (!this.stream || this.muted) {
            return;
        }
        let energy = 0;
        for (const value of samples) {
            energy += value * value;
        }
        const rms = Math.sqrt(energy / samples.length) / 32768;
        const speaking = this.state === "speaking";
        const active = rms > Math.max(speaking ? .048 : .015, this.noise * 3);
        if (this.state === "listening" && !active) {
            this.noise = this.noise * .97 + .03 * Math.min(rms, .02);
        }
        if (this.state === "recording" || this.state === "listening") {
            this.dialog.style.setProperty("--level", 1 + Math.min(.15, rms));
        }
        if (this.state !== "recording") {
            this.preRoll.push(samples);
            if (this.preRoll.length > 18) {
                this.preRoll.shift();
            }
            this.loud = active ? this.loud + 1 : Math.max(0, this.loud - 2);
            if (this.loud >= (speaking ? 10 : 6)) {
                this.beginTurn(this.preRoll);
            }
            return;
        }
        const turn = this.turn;
        turn.frames.push(samples);
        turn.count++;
        turn.quiet = active ? 0 : turn.quiet + 1;
        if (turn.quiet >= 38 || turn.count >= 1390) {
            turn.finished = true;
            this.status("thinking", "Thinking…");
        }
        this.flush(turn);
    }

    flush(turn) {
        if (turn.socket.readyState !== WebSocket.OPEN) {
            return;
        }
        while (turn.frames.length >= 5 || (turn.finished && turn.frames.length)) {
            const group = turn.frames.splice(0, 5);
            const pcm = new Int16Array(group.length * 320);
            group.forEach((frame, i) => pcm.set(frame, i * 320));
            turn.socket.send(pcm);
        }
        if (turn.finished) {
            turn.socket.send("end");
        }
    }

    beginTurn(frames) {
        this.cancelTurn();
        clearTimeout(this.idle);
        this.status("recording", "I’m listening…", "");
        const socket = new WebSocket(new URL(document.querySelector("[data-sample]") ? "/voice/turn?sample=1" : "/voice/turn", location.href.replace(/^http/, "ws")));
        socket.binaryType = "arraybuffer";
        const turn = this.turn = {
            socket, frames, count: frames.length, quiet: 0, answer: "", sources: new Set(), until: 0
        };
        socket.onopen = () => {
            if (turn !== this.turn) {
                return;
            }
            socket.send(JSON.stringify({ threadId: this.threadId, receiptId: this.receiptId, language: this.language.value, history: this.history.slice(-6) }));
            this.flush(turn);
        };
        socket.onmessage = event => {
            if (turn !== this.turn) {
                return;
            }
            if (event.data instanceof ArrayBuffer) {
                this.play(turn, event.data);
                return;
            }
            const { type, text } = JSON.parse(event.data);
            switch (type) {
                case "preview":
                case "partial":
                    this.caption.textContent = text;
                    break;
                case "shopping":
                    turn.smartBuy = true;
                    turn.prompt = JSON.parse(text);
                    break;
                case "question":
                    this.caption.textContent = turn.question = text;
                    break;
                case "answer":
                    turn.answer += text;
                    this.caption.textContent = turn.answer;
                    break;
                case "error":
                    this.end(text);
                    break;
                case "completed": {
                    if (turn.recorded) {
                        break;
                    }
                    turn.recorded = true;
                    const entry = { question: turn.question, answer: turn.answer, language: text, smartBuy: !!turn.smartBuy };
                    if (entry.question.length <= 2000 && entry.answer.length <= 4000) {
                        this.history.push(entry);
                    }
                    this.log.textContent += "You · " + turn.question + "\nRupiq · " + turn.answer + "\n\n";
                    this.log.scrollTop = this.log.scrollHeight;
                    this.callback.invokeMethodAsync("RecordTurn", this.threadId, entry, turn.prompt ?? null).catch(() => {
                        this.log.textContent += "This reply could not be saved to chat.\n";
                        this.querySelector("details").open = true;
                    });
                    break;
                }
                case "written":
                case "done":
                    turn.done = true;
                    if (type === "written") {
                        this.querySelector("details").open = true;
                    }
                    turn.timer = setTimeout(() => this.listen(type === "written" ? text : "Ask a follow-up or a new question."),
                        Math.max(0, turn.until - this.context.currentTime) * 1000 + 180);
                    break;
            }
        };
        socket.onclose = () => {
            if (turn === this.turn && !turn.done) {
                this.end("Voice connection interrupted. Try again or use chat.");
            }
        };
    }

    play(turn, bytes) {
        this.status("speaking", "Speaking");
        const pcm = new Int16Array(bytes);
        const buffer = this.context.createBuffer(1, pcm.length, 16000);
        const samples = buffer.getChannelData(0);
        for (let i = 0; i < pcm.length; i++) {
            samples[i] = pcm[i] / 32768;
        }
        const node = this.context.createBufferSource();
        node.buffer = buffer;
        node.connect(this.context.destination);
        node.onended = () => turn.sources.delete(node);
        turn.sources.add(node);
        const start = Math.max(turn.until, this.context.currentTime + .04);
        node.start(start);
        turn.until = start + buffer.duration;
    }
}

customElements.define("rupiq-call", RupiqCall);

window.rupiqOpenCall = (element, ...args) => element.openCall(...args);
