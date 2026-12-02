# Optional AI coach analysis

## Scope and authority

`Analysis/NimCoach.cs` handles the optional post-run analysis. `Analysis/NimProfileCoach.cs` and `UI/AiCoachScreen.cs` handle the on-demand aggregate Coach. Neither is a chatbot and neither accepts conversational input.

Local measurements, findings, drills and `SensAdvisor` remain authoritative. A hosted or local model only returns a structured candidate; the existing strict parsers reject malformed JSON, invented evidence, unsafe directions, unknown drills, excessive durations and sensitivity values that do not exactly match the local candidate. A rejected response never removes the local Coach.

AI analysis is disabled by default. The aggregate tab sends nothing when opened: the player must press **ANALYSE WITH AI**. Post-run analysis requires the master AI setting and a measured local finding; clean runs create no request. There are no automatic retries and no silent provider fallback.

## Hosted providers

`Analysis/ProviderGateway.cs` converts the same coach request for the selected service and extracts only its structured answer. The reviewed defaults are:

| Provider | Default model | Endpoint family |
|---|---|---|
| NVIDIA | `nvidia/nemotron-3.5-bolt-e4b` | NVIDIA chat completions |
| OpenAI | `gpt-6-luna` | OpenAI chat completions |
| Grok / xAI | `grok-4.3` | xAI chat completions |
| Anthropic | `claude-haiku-5-5` | Claude Messages with a constrained tool |
| Google | `gemini-3.8-flash` | Gemini `generateContent` |

Provider-specific fields are not leaked into another service. In particular, NVIDIA's thinking option stays with NVIDIA; OpenAI uses `max_completion_tokens` and `reasoning_effort: none`; Anthropic separates the system prompt; Gemini uses `responseSchema`. HTTP errors return only the status code, never a response body that might contain sensitive material.

A hosted provider may charge for API use. CA-VAL-AIM does not sell keys, include a shared key or test a paid key when Settings opens. NVIDIA development trials remain restricted to `--dev`; production requires a key that permits it.

## Per-user key storage

Settings → Gameplay selects the provider and saves that provider's key independently. Every key entered in the UI is encrypted using Windows DPAPI for the current Windows user and stored in `AiApiKeysProtected`. Plaintext is never serialized to settings, source, release assets or logs. Clearing one provider does not expose or erase another provider's key.

The legacy `AiApiKeyProtected` NVIDIA field still decrypts and is migrated by the compatibility adapter. `NVIDIA_API_KEY`, `OPENAI_API_KEY`, `XAI_API_KEY`, `ANTHROPIC_API_KEY` and `GEMINI_API_KEY` are optional session environment fallbacks; the app does not create or persist those variables. DPAPI protects stored data against casual disclosure and other Windows users, not malware already running as the same user, and plaintext necessarily exists briefly in memory for HTTPS.

## Data boundary

Depending on the analysis scope, a request contains only:

- drill, tier, duration, map, weapon, sensitivity/DPI and shot/kill counts;
- at most 100 finite aggregate metric values;
- aggregate skill ratings, trends and confidence;
- local findings, evidence, the locally allowed drills and direction rules;
- the local plan and local sensitivity candidate.

It does **not** contain raw frames, replay files, account identifiers, VALORANT configuration, conversational text or API keys belonging to another provider. Aggregate analysis is signed with the profile, run count, sensitivity, DPI, provider and model. A stale result cannot create a playlist or start an A/B test, including an immediate click after measurements change.

## Response and practice contract

Post-run responses require a diagnostic summary, 1–8 exact `metric_key: value` evidence entries and up to three unique allowed tasks (3–15 minutes each, at most 30 minutes total). Clean runs receive no corrective tasks.

Aggregate responses require:

- a diagnostic summary and 1–10 exact evidence entries supplied by the request;
- 1–4 unique, locally allowed drills, 3–15 minutes each and at most 45 minutes total;
- concrete instructions and directions that do not worsen the measured fault;
- a sensitivity direction and value exactly matching `SensAdvisor`, or `keep` with the current value when no local candidate exists.

**CREATE TIMED PLAYLIST** calls `PlaylistStore.ReplaceRuns` with every validated drill and its exact minutes, recoil and `1x` sensitivity. Creating it again on the same day updates that AI playlist instead of duplicating it. **RUN MATCHED A/B TEST** calls `PracticeScreen.Compare`; AI never writes sensitivity settings.

## Optional local AI

`Analysis/LocalModelManager.cs` manages a separate, user-initiated GGUF and llama.cpp runtime installation under `local-ai` beside the game executable. Nothing is preinstalled, included in Git, exported with Godot or accepted into the installer. Opening Settings or the AI tab never downloads a file or starts a server.

The catalog is compiled into the application and displays parameters, exact bytes, SHA-256, filenames, source and license before download:

| Tier | Model | GGUF bytes | License |
|---|---|---:|---|
| Light | Qwen2.5 0.5B Instruct Q4_K_M | 491,400,032 | Apache 2.0 |
| Medium | Qwen2.5 1.5B Instruct Q4_K_M | 1,117,320,736 | Apache 2.0 |
| Large | Qwen2.5 7B Instruct Q4_K_M, two parts | 4,683,073,632 total | Apache 2.0 |

The large model's two files are 3,993,201,344 and 689,872,288 bytes. Every part has its own pinned SHA-256. The runtime is the official `llama-b12868-bin-win-vulkan-x64.zip` (39,467,608 bytes, SHA-256 `1f752e73e83deb161133ab79538883525cfc18d8c84a37c4fb61f072ced213e0`) from ggml-org's `b12868` release, under MIT.

Downloads use `.part` files, cancellation, exact size enforcement and SHA-256 verification before atomic promotion. Runtime archives are checked for unsafe paths before extraction. Model and upstream license files remain beside the downloaded model; the llama.cpp license remains beside the runtime.

The game folder must be genuinely writable. A protected Program Files installation shows an administrator/portable-folder explanation and does not weaken ACLs, silently elevate or pretend an AppData fallback is the game folder.

Inference starts only for an actual local analysis request. The owned `llama-server` process binds to `127.0.0.1:8765`, uses a 4096-token context, polls health and is stopped after use and on application/gameplay transitions. It is never exposed on `0.0.0.0`, never receives a hosted-provider key and never falls back to a paid API. Local responses pass through exactly the same strict parsers as hosted responses. Small models can still fail semantic validation; validation is never relaxed to compensate.

The large tier can exceed comfortable GPU residency on an 8 GB card once the game and KV cache are included. The UI presents resource warnings rather than promising full-GPU performance. No live model quality, latency or memory claim is made without a separate measured run.

## Offline checks and development

`ProviderGatewayChecks` verifies request shapes, response extraction and DPAPI round trips without network access. `LocalModelChecks` uses fake HTTP/process fixtures for catalog, paths, partial files, size/hash failures, safe extraction, cancellation and loopback process arguments. The normal self-test never contacts a real provider or downloads a model.

For a no-network aggregate UI test, `--dev --screen aicoach --fakecoach full --aicoach-check` uses a locally validated fixture and verifies result display, exact playlist minutes, `1x` sensitivity and idempotent creation. `--aicoach-demo` only prepares that visual fixture.

`--ai-trace` prints a structured model response in development only, never an Authorization or provider-key header. Do not put real keys in commands that may be retained in shell history; use the Settings UI for normal use.

Official references:

- NVIDIA model/API: <https://build.nvidia.com/nvidia/nemotron-3.5-bolt-e4b>
- OpenAI model: <https://platform.openai.com/docs/models/gpt-6-luna>
- xAI model catalog and structured outputs: <https://docs.x.ai/docs/models>, <https://docs.x.ai/docs/guides/structured-outputs>
- Anthropic models and structured outputs: <https://platform.claude.com/docs/en/models/overview>, <https://platform.claude.com/docs/en/build-with-claude/structured-outputs>
- Gemini models and structured output: <https://ai.google.dev/gemini-api/docs/models>, <https://ai.google.dev/gemini-api/docs/structured-output>
- Qwen GGUF repositories: <https://huggingface.co/Qwen>
- llama.cpp: <https://github.com/ggml-org/llama.cpp>
