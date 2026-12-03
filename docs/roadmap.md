# Roadmap

The complete target is in product-spec.md. This roadmap deliberately distinguishes an execution foundation from a supported daily-use IDE.

## Foundation alpha

- Native Windows shell and identity.
- Local script editing with persistent PS7/5.1 sessions.
- F5/F8, stream output, prompts, cancellation and restart.
- Theme selection and document recovery.
- Local/Git workspace explorer and explicit Git operations.
- Optional selected-code OpenAI assistance with reviewed edits.
- Windows build and synthetic engine smoke tests.

Exit gate: green Windows CI plus manual verification of document handling, prompts, trust, Git credentials, AI edit review and UI accessibility. No production-ready claim before that verification.

## Language services and debugging

- Integrate PSES using named pipes and a debug adapter.
- Validate currently supported PS7 and best-effort PS5.1 behavior separately.
- Completion, hover, go-to-definition, diagnostics, formatting and code folding.
- Breakpoints, stepping, watches and call stack.
- Capability-specific UI; unavailable features must be visibly disabled or omitted.

## Administration workflows

- Parameter launch forms and command explorer.
- Pester invocation in an explicit test action with clear execution consequences.
- Workspace search, pinned scripts and profiles.
- Verified module/tenant context where APIs expose it; distinguish manual labels.
- Native-terminal/ConPTY support and controlled SSH/WSMan sessions.
- Structured object viewer and deliberate exports.

## Provider and GitHub expansion

- Organization-approved Azure OpenAI/Foundry with user-scoped Entra sign-in.
- Copilot SDK adapter with tools disabled by default and explicit permission handling.
- Local inference adapter that verifies local models and disables cloud forwarding.
- Workspace-level provider policies and request usage reporting.
- GitHub repository picker and pull-request links without broad admin scopes.

## Supported distribution

- Manual Windows UI/accessibility regression evidence.
- Measured startup and idle/editor/session memory costs.
- Signed installer and artifacts, dependency inventory, and documented update validation.
- Explicit runtime discovery/update management with stable/LTS choices.
- A selected project license and contribution policy.
- A supported release with a published compatibility matrix.
