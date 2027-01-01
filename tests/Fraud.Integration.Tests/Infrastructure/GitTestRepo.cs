using System.Diagnostics;
using Fraud.Collectors.Evaluation;

namespace Fraud.Integration.Tests.Infrastructure;

/// <summary>
/// Geçici, gerçek bir git deposu: kaynak denetimi (HEAD, temiz ağaç, izlenen dosya) sahte olmadan sınanır. Uzak depo yoktur.
/// </summary>
internal sealed class GitTestRepo : IDisposable
{
    public GitTestRepo()
    {
        Root = Directory.CreateTempSubdirectory("fraud-git-it-").FullName;
        Git("init", "-q");
        File.WriteAllText(Path.Combine(Root, ".gitignore"), "data/\n");
        Commit(RepoContext.MarkerFile, "<Solution />\n");
    }

    public string Root { get; }

    public RepoContext Context => RepoContext.Find(Root);

    /// <summary>Dosyayı yazar, commit eder ve yeni HEAD'i döner. İçerik aynıysa HEAD değişmez.</summary>
    public string Commit(string relative, string content)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        Git("add", "-A");
        if (Git("status", "--porcelain").Length > 0)
        {
            Git("-c", "user.name=deneme", "-c", "user.email=deneme@ornek.test", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "deneme");
        }

        return Head;
    }

    public string Head => Git("rev-parse", "HEAD");

    private string Git(params string[] arguments)
    {
        var psi = new ProcessStartInfo(GitExecutable.Resolve(null)) { WorkingDirectory = Root };
        string[] all = ["-c", "core.autocrlf=false", .. arguments];
        foreach (var a in all)
        {
            psi.ArgumentList.Add(a);
        }

        return ProcessRunner.Run(psi, TimeSpan.FromSeconds(30)) is { ExitCode: 0 } r
            ? r.Output.Trim()
            : throw new InvalidOperationException("git başarısız: " + string.Join(' ', arguments));
    }

    public void Dispose()
    {
        // git nesne dosyaları salt okunurdur; Windows'ta işaret kalkmadan silinmez.
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
    }
}
