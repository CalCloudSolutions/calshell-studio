# Git and script workspaces

## Repository roles

| Repository | Contents |
| --- | --- |
| CalCloudSolutions/calshell-studio | Application source, documentation, tests, workflows |
| Separate personal script repository | Reusable scripts and their history |
| Separately authorized client repositories | Client-specific scripts and approved documentation |

Do not use the app's public source repository as the default script-storage location.

## Local-first behavior

Open Folder works with a normal local directory. Clone Repository makes a local working copy of an explicitly selected GitHub HTTPS repository. The working copy remains usable offline. GitHub is the remote versioned copy, not a network drive that every edit depends on.

| Action | Effect |
| --- | --- |
| Save | Writes the current local file |
| Stage | Selects local changes for the next commit |
| Commit | Creates a local history entry |
| Push | Publishes local commits to the configured remote branch |
| Fetch | Retrieves remote history without integrating it |
| Pull | Integrates only a fast-forward in the initial implementation |

Review the file list, diff and remote before any write. A divergent branch needs deliberate conflict resolution outside the initial fast-forward-only flow. The app must not silently force-push, discard changes or run a reset.

Git Credential Manager provides browser-based GitHub sign-in. The account and repository permissions remain those of that credential; the use of GCM does not itself restrict a credential to a single repository.

For references and authentication details, see https://docs.github.com/en/get-started/git-basics/caching-your-github-credentials-in-git.
