# CalShell Studio Privacy Policy

Last updated: December 17, 2026

CalShell Studio is a Windows PowerShell workspace by CalCloud Solutions. This policy describes how the app handles information when you edit and run scripts, use Git, or request optional Script Assist.

## Files, preferences and recovery

The app reads files and folders you choose to open and writes scripts to locations you choose. Your scripts and file paths may contain personal information. The editor keeps this information on your computer unless you choose to share it, such as through Git or Script Assist, or run a script that sends it elsewhere.

CalShell stores preferences such as appearance, editor font size and the selected AI model in your Windows user profile. It can keep a local copy of unsaved edits so you can recover them after an interrupted session. Windows Data Protection API (DPAPI) protects these recovery drafts for your Windows user account. CalShell also uses DPAPI to protect an OpenAI API key if you choose to save one. The saved key is kept in app data outside your script workspace.

You can access and manage saved scripts in the folders where you saved them. You can decline recovery when the app offers to restore drafts. Use the saved-key removal option in Script Assist to delete the stored API key from CalShell. To revoke an API key, use the controls in your OpenAI account.

## Client tabs and Microsoft sign-in

CalShell saves open client names, tab order, selected tab, folder paths, engine choices and optional tenant and subscription identifiers on this computer using DPAPI for your Windows account. Closing the application retains those profiles. Close an individual client tab to remove its profile. Recovery drafts are kept separately for each client. Avoid writing passwords or tokens into scripts or tab names.

Client profiles exclude trust decisions, PowerShell variables, output, passwords and authentication tokens. When you choose to connect, the installed Microsoft modules communicate with Microsoft to sign you in. CalShell requests process-scoped contexts. If the account picker needs a window handle that the session cannot provide, CalShell retries that sign-in with Microsoft's device code flow. Complete only sign-ins you initiated and keep the code private. Windows and the modules may retain sign-in information independently. Closing a client tab does not revoke those credentials. Review the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement) for information about Microsoft services.

## PowerShell 7 update checks

At startup and when you check for updates in Help, CalShell contacts the public PowerShell release API on GitHub. GitHub receives standard network information such as your IP address and the CalShell application name. The app compares versions locally and sends no scripts, tenant IDs, credentials or installed PowerShell versions in this request. Ignored versions are stored in local preferences. On approval, CalShell downloads the official PowerShell package from GitHub to a temporary folder on your computer. It checks the file size and SHA-256 digest against the release metadata before opening Windows App Installer. The package can remain in that folder after installation. See the [GitHub privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

## Console output

**Copy all** places the displayed output on the Windows clipboard. **Export** saves it as a plain text file where you choose. Output may contain identifiers, credentials and other sensitive details. Review it before sharing. Clipboard history, synchronization and file backups depend on your Windows and storage settings.

## Running scripts

CalShell starts the PowerShell engine you select when you run a command or script in a trusted workspace. The commands you run use your Windows permissions. They may read, change or transmit information depending on their contents and the modules or services they call. Review scripts before running them, especially when they handle personal or confidential information.

## Git and GitHub

If you use CalShell’s Git features, the app calls the Git tools installed on your computer. When you choose a remote operation, such as clone, fetch, pull or push, those tools communicate with GitHub. A push can send repository contents, commit messages, and author information such as a name or email address. Installed Git credential tools handle authentication. GitHub handles data it receives under the [GitHub privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

## Optional Script Assist

Script Assist sends a request only after you preview it and choose to send it. The request goes directly to the OpenAI API over HTTPS. It includes your chosen action, instruction, target PowerShell engine and model. Selection-based actions include the source text shown in the preview. Draft script and draft command requests use the instruction without including editor text. Your OpenAI API key authenticates the request.

Share only the code and context needed for your request. Avoid sending personal information, secrets, or confidential material. CalShell asks OpenAI to disable response storage using the API’s `store` setting. OpenAI’s processing, monitoring and retention rules still apply. See [OpenAI’s API data controls](https://developers.openai.com/api/docs/guides/your-data).

You can use the editor and PowerShell features without making a Script Assist request. You decide what text to send each time. For information already sent to GitHub or OpenAI, use the appropriate service’s privacy and account controls.

To report inappropriate Script Assist output, choose **Report inappropriate output** in the app or open the [CalCloud.me contact form](https://calcloud.me/contact). The button opens the form in your browser without attaching your prompt, source code, response, or API key. CalCloud Solutions receives the information you choose to submit and uses it to review and respond to your report. Describe the issue and share only a redacted excerpt if needed.

## Privacy requests

For questions about this policy or to request access to, correction of, or deletion of personal information held by CalCloud Solutions in connection with CalShell Studio, contact us through [CalCloud.me](https://CalCloud.me). Please leave API keys, scripts and other sensitive information out of your initial message.
