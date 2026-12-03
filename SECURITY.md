# Security reporting

Do not disclose API keys, passwords, tokens, customer data, or exploit details affecting another system in a public issue.

If GitHub private vulnerability reporting is enabled for this repository, use the Security tab's private reporting option. If it is unavailable, request a private reporting channel through the maintainer's public contact route at https://CalCloud.me without sending vulnerability details in the initial public message.

## Supported versions

CalShell Studio currently has development/alpha builds only. There is no supported production release or security-response SLA yet. Security fixes will be applied to the active development branch.

## Scope

Relevant reports include command injection in process arguments, execution without an explicit user action, credential exposure, workspace escape, unsafe AI-context transmission, and unverified update execution.

The editor intentionally executes PowerShell code the user chooses to run. Process separation does not confine that code. Workspace trust is a consent boundary, not a sandbox or a certification of safety.
