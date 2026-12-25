// Average microphone samples into 20 ms frames of 16 kHz mono signed PCM.
class VoiceCapture extends AudioWorkletProcessor {
    constructor() {
        super();
        this.samples = new Int16Array(320);
        this.index = this.phase = this.sum = this.count = 0;
    }
    process(inputs) {
        const input = inputs[0][0];
        if (!input) {
            return true;
        }
        for (const sample of input) {
            this.sum += sample;
            this.count++;
            this.phase += 16000;
            if (this.phase >= sampleRate) {
                this.phase -= sampleRate;
                this.samples[this.index++] = Math.round(Math.max(-1, Math.min(1, this.sum / this.count)) * 32767);
                this.count = this.sum = 0;
                if (this.index === 320) {
                    this.port.postMessage(this.samples, [this.samples.buffer]);
                    this.samples = new Int16Array(320);
                    this.index = 0;
                }
            }
        }
        return true;
    }
}
registerProcessor("rupiq-capture", VoiceCapture);
