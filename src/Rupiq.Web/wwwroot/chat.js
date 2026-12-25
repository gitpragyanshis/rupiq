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
