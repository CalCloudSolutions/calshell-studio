# Git and AI integration boundaries

This document describes the initial implementation. These integrations are optional; local editing and PowerShell sessions do not depend on either service.

## Git

`CalShell.Core.Git.GitService` discovers `Git\cmd\git.exe` only under the standard Windows Program Files locations. It does not search the current directory or inherited PATH. Install Git for Windows with Git Credential Manager, then reopen the app if it was installed while CalShell was running.

The caller must require explicit workspace trust before using the service. Workspace trust is a user decision, not a sandbox or a proof that repository content is harmless. Git configuration is still read for normal repository settings and author identity.

Supported operations:

- Status uses porcelain v1 with NUL delimiters, including both rename paths.
- Diff disables external diff and text conversion.
- Stage takes explicit file paths. It rejects directories, paths outside the repository, `.git` metadata, and selected files with Git LFS or custom filter attributes.
- Commit uses the staged index and a message supplied over standard input. It does not stage files automatically. If system, user or repository configuration enables commit signing, the operation stops and directs the user to their existing Git client.
- Fetch uses the `origin` remote.
- Pull permits a fast-forward only from the same-named branch on `origin`.
- Push sends the current local branch to the same-named branch on `origin` and records the upstream. It never force-pushes or mirrors the repository.
- Clone requires a new destination folder whose parent exists.

The first release permits only HTTPS `github.com/owner/repository` remotes without embedded credentials, query parameters or fragments. The service validates the effective remote URL after Git's URL rewrites, requires one destination, disables redirects and permits only HTTPS transport. SSH, Enterprise hosts and multiple push destinations are outside this initial scope.

Git Credential Manager handles browser authentication and any required MFA. CalShell does not receive a GitHub password or embed a developer token. Credentials remain subject to the permissions granted to their GitHub account and GCM authorization; this design does not claim that every GCM credential is restricted to a single repository.

### Deliberate restrictions

The built-in operations disable Git hooks, filesystem-monitor commands, content filter processes, external diff/text conversion and automatic maintenance. They never invoke a signing helper: a configured signing requirement causes a clear failure, and otherwise the commit is unsigned. Git's terminal credential prompt is disabled, while Credential Manager can use its browser/GUI flow. Submodules are not recursively fetched or checked out.

Clones or pulls containing LFS/custom-filter files can leave their stored representation, such as an LFS pointer, in the working tree. After a successful clone or pull, the service checks tracked file attributes and appends a visible warning when filters are declared or the check cannot be completed. Such repositories should use their regular Git client for filter-sensitive work. CalShell blocks staging files with a filter attribute so it does not silently replace a filtered representation with raw file contents.

Use a full Git client when a workflow requires commit hooks, signed commits, Git LFS, submodules, merge/rebase conflict resolution, a different upstream branch, or a non-GitHub remote. An upstream rule requiring signed commits may reject a CalShell commit. The application does not weaken that server policy.

Cancellation and timeout stop the child process tree, but they cannot undo changes a Git command already completed. After interrupting a mutation, refresh status and inspect the repository before retrying. Output is bounded; a size-limit result likewise asks for a status refresh rather than implying rollback.

## AI

`CalShell.Core.AI.ICodeAssistant` is the provider boundary. The initial `OpenAiAssistant` uses only the OpenAI Responses endpoint at `https://api.openai.com/v1/responses`. HTTP redirects are disabled. Users configure a model ID available to their API project; the app does not hard-code a claim about the newest model.

The request contains the user's explicit prompt, selected source text and target PowerShell engine. The service has no filesystem, Git, terminal or other execution tools. It does not discover repository content, gather terminal history, apply edits or execute responses.

The UI owns consent/context preview, per-user protected key storage, response review and stale-selection checks. The service accepts a key in memory and does not persist or log it. Provider error bodies are not displayed because they can contain request data or key fragments. Response text is untrusted content for the UI to render as text.

Requests use `store: false`, an explicit output-token limit, a bounded input selection and no tools. `store: false` does not promise zero retention: provider abuse monitoring and other applicable data controls can still apply. API billing is distinct from the ChatGPT application; any promotional API credits depend on the user's eligibility and API account.

`AiResponse.ProposedReplacement` is populated only when a complete response contains exactly one PowerShell/PS1/PWSH fenced code block. Multiple or incomplete blocks are not offered for replacement. This parsing is a UI convenience, not a correctness or security check. The user must review the exact before/after text, and running code remains a separate action.

The application does not send client material merely because a workspace is open or trusted. Users must check the selected context for credentials, personal information and client data before sending it to their chosen provider. Secret detection cannot guarantee that all confidential content is recognized.

## Validation performed during implementation

Isolated temporary Linux Git repositories were used to validate the command semantics for literal pathspecs, stdin commit messages, NUL-delimited rename ordering, custom-filter configuration enumeration, filter-attribute detection, effective signing-policy reads, and status/diff with executable filters disabled. A harmless credential-helper fixture also confirmed that the explicit helper reset suppresses a URL-specific custom helper. These checks passed without touching a user repository or network remote.

This check is not a Windows end-to-end test. Git Credential Manager browser sign-in, remote clone/push/pull, Windows process cancellation and live AI responses require testing on Windows with an authorized test repository/API account. No live API request or client administration script was executed during development.

## Primary references

- [GitHub credential caching and Git Credential Manager](https://docs.github.com/en/get-started/git-basics/caching-your-github-credentials-in-git?platform=windows)
- [Git porcelain status format](https://git-scm.com/docs/git-status)
- [Git configuration](https://git-scm.com/docs/git-config)
- [OpenAI Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create)
- [OpenAI API data controls](https://developers.openai.com/api/docs/guides/your-data)
- [ChatGPT and API billing](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform)

