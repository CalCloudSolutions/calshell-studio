namespace CalShell.Core.Git;

public static class WorkspacePolicy
{
    // Do not launch Git for discovery. A worktree can have a .git file instead of a directory.
    public static bool IsPlainLocalFolder(string folder, bool script = false)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder) || folder[1] != ':' ||
                new DriveInfo(folder).DriveType != DriveType.Fixed ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_DIR")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GIT_WORK_TREE"))) return false;
            if (script)
            {
                var file = new FileInfo(folder);
                if (!file.Exists || file.LinkTarget != null) return false;
                folder = file.DirectoryName!;
            }
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            {
                if (!dir.Exists || dir.LinkTarget != null ||
                    dir.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) return false;
                try { File.GetAttributes(Path.Combine(dir.FullName, ".git")); return false; }
                catch (FileNotFoundException) { }
                if (File.Exists(Path.Combine(dir.FullName, "HEAD")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "objects"))) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
