# rupiq
An AI-powered savings coach, built with Sarvam AI.

## Local setup

Copy `appsettings.example.json` to `appsettings.json` and fill in your local values.
Keep credentials blank in the example. Group related settings in sections such as `ConnectionStrings` and `Sarvam`.

Install Gitleaks (e.g. `brew install gitleaks` on macOS), then run
`git config --local core.hooksPath .githooks` in each clone.
The pre-push hook checks outgoing commits for local settings files and
scans them with Gitleaks. New branches may trigger a full history scan.
Pushes are blocked if the scan fails. Local hooks can be bypassed.
