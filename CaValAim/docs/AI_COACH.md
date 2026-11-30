# Optional Bolt coach analysis

## Scope

`Analysis/NimCoach.cs` evaluates **Nemotron 3.5 Bolt E4B** as an optional post-run analyst. It is not a chatbot and has no user-text input. The local coach, measurements and neural forecasts remain authoritative; Bolt only returns a structured analysis and practice suggestions.

Analysis is **off by default** and requires all of these:

- `AI ANALYSIS` is enabled in Settings → Gameplay (`AiCoachEnabled`);
- a key with the required permission is available;
- the run has a local diagnosis that justifies corrective analysis.

Development trials must stay in `--dev`. Production use requires a key that explicitly permits production. Clean runs with no local diagnosis stay entirely local and create no API call.

## Key storage

Users can paste an `nvapi-...` key in **Settings → Gameplay**. It is stored as `AiApiKeyProtected`, encrypted with Windows DPAPI for the current user. `NVIDIA_API_KEY` remains supported as an environment fallback. The plaintext key is never written to settings, source, release assets or logs. The **CLEAR** button removes the protected value and disables analysis; saving an empty field does not silently clear it.

## Data boundary

The request contains only:

- drill, tier, duration, map, weapon, sensitivity/DPI and shot/kill counts;
- at most 100 finite aggregate metric values;
- the local diagnoses, their evidence and the allowed drills/direction rules.

It does **not** contain frames, replay data, telemetry files, account identifiers, VALORANT configuration or conversational text. Requests go only to `https://integrate.api.nvidia.com/v1/chat/completions` with a 12-second timeout and no automatic retry. Request construction and semantic validation run on Godot's main thread; only HTTP I/O runs on the worker.

## Response contract

Bolt uses `response_format: json_schema`, `enable_thinking: true`, `stream: false` and a fixed seed. Thinking is enabled because live testing showed materially better evidence and task quality; it runs asynchronously and does not block play. A response is accepted only when it has:

- a diagnostic summary related to the local finding, not only metrics;
- 1–8 evidence entries in `metric_key: value` form whose numeric value matches a metric actually sent in the request, not context-only values;
- 1–3 tasks with unique, resolvable drills allowed by the local diagnosis;
- 3–15 minutes per task and at most 30 minutes total;
- 1–4 concrete instructions per task;
- no direction that increases or preserves the measured fault (for example, higher moving-shot share for `RUN_GUN`).

Unknown drills, invented evidence, malformed JSON, excessive tasks and contradictory advice are rejected. The local review remains visible during the request and is the fallback on any error.

## Development run

```powershell
$env:NVIDIA_API_KEY = 'nvapi-...'
# Enable AI ANALYSIS in a throw-away settings file, then:
& $env:GODOT --path CaValAim -- --dev --data-dir .tmp-selftest/ai-data --valorant-dir .tmp-selftest/ai-valorant --mode counterstrafe --simaim good --duration 8 --ai-trace
```

`--ai-trace` prints the structured response, accepted or rejected, in development only, never the Authorization header. Run long enough for the asynchronous response to arrive; headless fixed-FPS frames may finish faster than wall time.

Model/API references:

- <https://build.nvidia.com/nvidia/nemotron-3.5-bolt-e4b>
- <https://build.nvidia.com/nvidia/nemotron-3.5-bolt-e4b/apireference>
- [NVIDIA API Trial Terms](https://assets.ngc.nvidia.com/products/api-catalog/legal/NVIDIA%20API%20Trial%20Terms%20of%20Service.pdf)
