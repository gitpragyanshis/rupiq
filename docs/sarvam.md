# Sarvam models and provider policy

[← Rupiq](../README.md) · [Documentation](README.md)

## Models and language-specific voices

Edit the existing `Sarvam` section of `src/Rupiq.Api/appsettings.json`. The [example settings](../src/Rupiq.Api/appsettings.example.json) list every default, including all 11 voices. Keep your API key in the ignored local file. Restart the API after changes.

**Chat → Listen** and **Chat → Voice** both use `Models.TextToSpeech` and select a speaker from `Voices` using the reply language. Chat returns MP3 audio. Hands-free conversations stream 16 kHz mono PCM. Changing a voice changes both experiences.

For example, to change just the Odia speaker, merge this entry into the existing settings. Other languages retain their defaults.

```json
{
  "Sarvam": {
    "Voices": {
      "od-IN": "niranjan_or_companion"
    }
  }
}
```

Choose exact, lowercase persona IDs from the [Bulbul voice catalogue](https://docs.sarvam.ai/api/api-guides-tutorials/text-to-speech/voices). Odia uses `od-IN` as the settings key and `or` inside the persona ID. The default is `rashmita_or_companion`. The app handles the separate realtime transcription code automatically.

| Key under `Sarvam.Models` | Default | Other allowed IDs |
| --- | --- | --- |
| `SpeechToText` | `saaras:v4` | `saaras:v3` |
| `RealtimeSpeechToText` | `saaras:v4` | `saaras:v3-realtime` |
| `TextToSpeech` | `bulbul:v4-flash` | `bulbul:v3` |
| `ToolCalling` | `sarvam-105b` | `sarvam-105b-conversations` |
| `Conversation` | `sarvam-105b-conversations` | `sarvam-105b` |
| `Translation` | `sarvam-translate:v1` | — |
| `Categorization` | `sarvam-prism` | — |

The API checks the model allowlist, playback languages and speaker ID format at startup. The provider checks whether the exact speaker exists. For an explicit v3 rollback, remove the v4 `Voices` entries to use `shubh`, or supply classic v3 speaker names. There is no automatic model fallback. Document AI uses its extraction endpoint. Optional Clef screening remains controlled separately by `EnableClefPreScan`.

## AI provider policy

By default Rupiq uses only Sarvam's own models through official Sarvam APIs and the hackathon products listed in [AGENTS.md](../AGENTS.md). This applies to all current and future AI features. External inference gateways are excluded. The sole third-party exception is optional Clef receipt screening through Sarvam. If Sarvam is unavailable, receipts support manual entry.
