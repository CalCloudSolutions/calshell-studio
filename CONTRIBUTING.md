# Contributing

This is an early Windows desktop project. Original-source licensing is pending; discuss contribution terms with the owner before submitting substantial third-party contributions.

## Development

- Use the .NET 10 SDK on Windows x64.
- Keep UI state on the WPF dispatcher and process/network work asynchronous.
- Use absolute executable paths and ProcessStartInfo.ArgumentList. Never concatenate user data into a command shell.
- Preserve file encodings, dirty documents, cancellation, and session isolation.
- Keep keys, settings, recovery records, logs, and build artifacts out of the repository.
- Run the documented smoke checks using synthetic fixtures. Do not add production credentials or tenant calls to tests.

## Pull requests

Explain the user-visible problem, the behavior changed, and the validation performed. Mark untested paths explicitly. Include focused tests for execution, credential, data-loss, or network-boundary changes. Avoid adding packages or persistent background services without a concrete need.

No automatic execution of repository instructions, hooks, tests, profiles, or generated AI code should be introduced as a side effect of opening a folder.
