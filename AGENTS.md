# ScreenWatch AI — C# WebView2
- .NET 8 Windows Forms + WebView2. Korean UI. Keep the supplied screen design as reference.
- Free-only by default. Paid API calls may occur only for a manually requested analysis with a provider explicitly set to paid-allowed and fresh user approval; automatic capture must never call paid APIs. Never automatically transition to billing. Unknown free status means deny. Local Ollama only after local vision model validation. Do not transmit confidential data externally.
- Never write API keys, image bytes, prompt/result content to history or logs. API keys use Windows DPAPI CurrentUser.
- Never overwrite originals or guess arbitrary template field positions.
- Changes: update REQUIREMENTS.md, TODO.md, CHANGELOG.md, BUILD.md; run build and tests on Windows and report verification limitations.
- Do not commit Data, logs, credentials, bin, obj, release-output, user files or captures.
