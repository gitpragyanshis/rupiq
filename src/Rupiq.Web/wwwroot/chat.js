// Use the same Blazor input and validation for dropped files and pasted screenshots.
window.rupiqChat = {
    bind(root) {
        const field = root.querySelector("textarea");
        const picker = () => root.querySelector("input[type=file]");
        const hasFiles = event => event.dataTransfer.types.includes("Files");
        function attach(files) {
            const input = picker();
            if (!input || input.disabled) return;
            const transfer = new DataTransfer();
            for (const file of files) transfer.items.add(file);
            input.files = transfer.files;
            input.dispatchEvent(new Event("change", { bubbles: true }));
        }
        root.addEventListener("dragover", event => {
            if (!hasFiles(event)) return;
            event.preventDefault();
            root.classList.add("dragging");
        });
        root.addEventListener("dragleave", event => {
            if (!root.contains(event.relatedTarget)) root.classList.remove("dragging");
        });
        root.addEventListener("drop", event => {
            root.classList.remove("dragging");
            if (!hasFiles(event)) return;
            event.preventDefault();
            attach(event.dataTransfer.files);
        });
        root.addEventListener("paste", event => {
            if (!event.clipboardData.files.length) return;
            event.preventDefault();
            attach(event.clipboardData.files);
        });
        field.addEventListener("keydown", event => {
            if (event.key !== "Enter" || event.shiftKey || event.isComposing) return;
            event.preventDefault();
            root.querySelector(".send").click();
        });
        const log = root.querySelector("[role=log]");
        const observer = new MutationObserver(() => { log.scrollTop = log.scrollHeight; });
        observer.observe(log, { childList: true, subtree: true, characterData: true });
        log.scrollTop = log.scrollHeight;
    }
};

// A recording belongs to one mounted composer. Never keep listening after navigation.
window.rupiqVoice = {
    preference() {
        try {
            return localStorage.getItem("rupiq.language");
        } catch {
            return null;
        }
    },
    remember(code) {
        try {
            localStorage.setItem("rupiq.language", code);
        } catch {
            // Storage can be disabled in private browsing.
        }
    },
    async start(root) {
        const type = ["audio/webm", "audio/mp4", "audio/ogg"].find(t => MediaRecorder.isTypeSupported(t));
        if (!type) {
            throw new Error("No compatible audio encoder");
        }
        const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
        const release = () => stream.getTracks().forEach(track => track.stop());
        try {
            if (!root.isConnected) {
                throw new Error("Composer closed");
            }
            const recorder = new MediaRecorder(stream, { mimeType: type, audioBitsPerSecond: 64000 });
            const parts = [];
            recorder.ondataavailable = event => parts.push(event.data);
            const stop = () => {
                if (recorder.state !== "inactive") {
                    recorder.stop();
                }
                release();
            };
            const cancel = () => {
                root.discardVoice = true;
                stop();
            };
            const observer = new MutationObserver(() => {
                if (!root.isConnected) {
                    cancel();
                }
            });
            root.discardVoice = false;
            root.stopVoice = stop;
            root.audioReady = new Promise(resolve => {
                recorder.onerror = cancel;
                recorder.onstop = () => {
                    clearTimeout(timer);
                    observer.disconnect();
                    window.removeEventListener("pagehide", cancel);
                    release();
                    resolve();
                };
            });
            recorder.start();
            const timer = setTimeout(stop, 28000);
            observer.observe(document.body, { childList: true, subtree: true });
            window.addEventListener("pagehide", cancel);
            root.voiceBlob = () => new Blob(parts, { type });
            return type;
        } catch (error) {
            release();
            throw error;
        }
    },
    stop(root, discard) {
        root.discardVoice = discard;
        root.stopVoice?.();
    },
    async read(root) {
        await root.audioReady;
        const blob = root.voiceBlob();
        delete root.voiceBlob;
        delete root.stopVoice;
        delete root.audioReady;
        if (root.discardVoice || !blob.size) {
            return false;
        }
        root.pendingAudio = blob;
        return true;
    },
    takeAudio(root) {
        const blob = root.pendingAudio;
        delete root.pendingAudio;
        return blob;
    },
    async play(player, stream, hint) {
        const blob = new Blob([await stream.arrayBuffer()], { type: "audio/mpeg" });
        if (!player.isConnected) {
            return;
        }
        const url = URL.createObjectURL(blob);
        const showHint = () => {
            if (!player.isConnected || player.src !== url || player.ended) return;
            hint.textContent = player.error ? "Audio unavailable. You can still read the reply." : "Tap Play to hear the reply.";
            hint.hidden = false;
        };
        const events = new AbortController();
        const options = { signal: events.signal };
        const timer = setTimeout(showHint, 1200);
        player.addEventListener("playing", () => {
            clearTimeout(timer);
            hint.hidden = true;
        }, options);
        player.addEventListener("error", showHint, options);
        player.src = url;
        const observer = new MutationObserver(() => {
            if (!player.isConnected || player.src !== url) {
                clearTimeout(timer);
                events.abort();
                URL.revokeObjectURL(url);
                observer.disconnect();
            }
        });
        observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["src"] });
        // Playback permission may remain pending until a tap. Release the Blazor
        // composer once the audio is attached, independently of that permission.
        void player.play().catch(showHint);
    }
};

window.rupiqSimulation = async (action, settings = {}) => {
    const response = await fetch("/simulation/" + action, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Rupiq-Client": "Blazor" },
        body: JSON.stringify(settings)
    });
    return response.status;
};
