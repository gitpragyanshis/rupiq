# Code style

Always use braces for control flow, including single statements, in C# and Razor. Put opening and closing braces on their own lines. Run `make format` for C# and check Razor markup separately.

# AI provider policy

Use only Sarvam's own models through official Sarvam APIs for every AI feature in Rupiq, including decisions, document extraction, chat, speech and embeddings. Third-party models are excluded even when offered through Sarvam Token Factory. Never route inference through Cloudflare, another provider or a third-party fallback. If a capability is unavailable, use deterministic local logic, manual input or an explicit unavailable state. Keep tests offline with simulated responses.

The hackathon product allowlist is Sarvam 105B, Token Factory, Sarvam Prism, Saaras, Bulbul, Dictate, Mayura / Sarvam Translate, Document AI, Voice Agents, Content Studio and Cowork. Both the product and the underlying model must qualify. Hosting in Token Factory alone never qualifies a model. For receipts use only Document AI for files and Sarvam Prism for text decisions. Test the outbound model ID and input type when changing these integrations.

The only exception is Clef through the official Sarvam Decisions API for opt-in receipt pre-screening only. Keep Sarvam:EnableClefPreScan off by default. Never use it for extraction, categorization or fallback.
