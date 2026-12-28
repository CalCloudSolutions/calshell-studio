# Security and privacy

## Local execution

CalShell runs code with the user's permissions. It is not a sandbox. A separate process, read-only label, static diagnostic, AI answer or -WhatIf parameter does not establish that arbitrary code cannot change an environment.

Local folders outside Git allow manual runs without granting Git access. Repositories, Git operations, network locations and uncertain paths require trust. Opening or cloning must not run scripts, profiles, repository tasks, tests, or AI-generated code. Trust is reset for a new workspace. Execution policy and operating-system application controls are respected; there is no automatic bypass or elevation.

The initial worker uses a controlled host protocol. Native full-screen console applications and terminal-specific behaviors require separate terminal support; use an explicit external terminal where required. A cancellation may occur after side effects have happened. Forced session termination also loses live state.

## Credentials and recovery

API credentials are protected using Windows user-scoped encryption and stored outside script folders. This protects stored values from casual disclosure; it does not protect against malicious code already running as the same user.

Recovery is for document contents, not passwords, console history, or authenticated sessions. Even protected recovery can contain sensitive script text; respect endpoint access controls and retention needs. Shared workspaces must not contain the application's private settings or recovery data.

GitHub authentication is handled by installed Git Credential Manager. The application should never request a GitHub password or embed a common developer credential.

## AI requests

Script Assist is optional and requires an explicit request. Review the outbound context. Do not send confidential client data to an unapproved provider or account. The initial OpenAI adapter sends no shell tools, uses bounded output, and requests non-storage where supported; provider monitoring, caching and retention rules still apply.

OpenAI's API training defaults, abuse-monitoring retention and application-state controls are documented at https://developers.openai.com/api/docs/guides/your-data. ChatGPT and API billing are separate: https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform.

Generated changes are proposals. Review the diff and validate the code using the actual target engine and modules. Applying a proposal must not execute it. A stale proposal must not overwrite newer edits.

Future local-model support must use an actual downloaded local model and prevent cloud forwarding; a localhost address alone is not sufficient evidence of local inference.

## Public source and CI

This repository is public. Use synthetic sample data only. Keep client-specific scripts and outputs in separately authorized repositories. Git ignore patterns reduce accidental inclusion but do not inspect content or remove secrets already committed.

Builds run on GitHub-hosted Windows runners using read-only repository permissions. Workflows do not use production credentials and do not execute arbitrary user script libraries. Third-party Actions are pinned to reviewed commit IDs. Dependency updates still require review.

Development artifacts are not signed or production-certified. Signing and verified updates are required before a supported release.
