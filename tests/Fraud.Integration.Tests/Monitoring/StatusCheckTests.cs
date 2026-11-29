using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Fraud.Integration.Tests.Monitoring;

/// <summary>
/// <c>deploy/linux/status.sh --check</c>, sahte bir <c>docker</c> komutuyla (2026-11-29). Gerçek Docker'a dokunulmaz: Betiğin
/// bir kopyası geçici klasörde, PATH'in başındaki sahte <c>docker</c> ile çalışır. Kontrol kurulumu sırasında (tools konteyneri
/// açık) durdurulmuş network servisi "bilgi" sayılır, çıkış kodunu değiştirmez.
/// </summary>
public sealed class StatusCheckTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("status-check-");

    public void Dispose() => _dir.Delete(recursive: true);

    private const string FakeDocker = """
        #!/usr/bin/env bash
        dir="$(cd "$(dirname "$0")" && pwd)"
        if [ "$1" = "compose" ]; then
            shift
            while [ $# -gt 0 ]; do case "$1" in -f | --env-file) shift 2 ;; *) break ;; esac; done
            case "$1" in
                exec) echo '{alertname="Watchdog"} => 1 @[1]' ;;
                ps) if [ "$2" = "-q" ]; then echo "abc123"; else cat "$dir/states"; fi ;;
            esac
            exit 0
        fi
        case "$1" in
            ps)
                case "$*" in
                    *service=tools*) if [ -f "$dir/tools" ]; then echo "tools1"; fi ;;
                    *Ports*) echo "127.0.0.1:53000->3000/tcp" ;;
                esac
                ;;
            inspect) echo "fraudlab" ;;
        esac
        exit 0
        """;

    private static string? Bash()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // System32'deki bash.exe WSL'dir; testte yalnızca Git Bash kullanılır.
            var git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
            return File.Exists(git) ? git : null;
        }

        return File.Exists("/bin/bash") ? "/bin/bash" : null;
    }

    private (int Code, string Output) Run(string networkState, bool toolsRunning, string grafanaState = "running")
    {
        var bash = Bash();
        if (bash is null)
        {
            Assert.Skip("bash bulunamadı.");
        }

        var root = _dir.FullName;
        var bin = Directory.CreateDirectory(Path.Combine(root, "bin")).FullName;
        File.Copy(Path.Combine(Control.ControlRuleTests.RepoRoot(), "deploy", "linux", "status.sh"), Path.Combine(root, "status.sh"), overwrite: true);
        File.WriteAllText(Path.Combine(root, ".env"), "GRAFANA_PORT=53000\n");
        File.WriteAllText(Path.Combine(bin, "docker"), FakeDocker.ReplaceLineEndings("\n") + "\n");
        File.WriteAllText(Path.Combine(bin, "states"), string.Join('\n',
            "db running healthy", "ct-follow running healthy", "network " + networkState, "prometheus running healthy",
            "grafana " + grafanaState, "port-audit running healthy", "port-audit-exporter running healthy") + "\n");
        File.Delete(Path.Combine(bin, "tools"));
        if (toolsRunning)
        {
            File.WriteAllText(Path.Combine(bin, "tools"), "");
        }

        // PATH betiğin içinde POSIX yoluyla kurulur (Windows'ta "C:" iki nokta PATH'i bozardı).
        File.WriteAllText(Path.Combine(root, "run.sh"),
            "cd \"$(dirname \"$0\")\" && chmod +x bin/docker && PATH=\"$PWD/bin:$PATH\" exec bash ./status.sh --check\n");

        var psi = new ProcessStartInfo(bash, [Path.Combine(root, "run.sh")])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
        };
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000), "status.sh 60 saniyede bitmedi.");
        return (process.ExitCode, output.Trim());
    }

    [Fact]
    public void Stopped_network_during_a_control_build_is_informational_and_exit_code_stays_zero()
    {
        var (code, output) = Run("exited", toolsRunning: true);

        Assert.Equal(0, code);
        Assert.StartsWith("fraud-lab: temiz; bilgi: kontrol kurulumu çalışıyor", output, StringComparison.Ordinal);
        Assert.DoesNotContain("konteyner:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Stopped_network_without_a_control_build_is_still_a_container_problem()
    {
        var (code, output) = Run("exited", toolsRunning: false);

        Assert.Equal(3, code);
        Assert.Contains("konteyner: network:exited", output, StringComparison.Ordinal);
        Assert.DoesNotContain("bilgi:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unhealthy_network_and_other_stopped_services_are_never_hidden_by_a_control_build()
    {
        var unhealthy = Run("running unhealthy", toolsRunning: true);
        Assert.Equal(3, unhealthy.Code);
        Assert.Contains("network:unhealthy", unhealthy.Output, StringComparison.Ordinal);

        var other = Run("exited", toolsRunning: true, grafanaState: "exited");
        Assert.Equal(3, other.Code);
        Assert.Contains("konteyner: grafana:exited", other.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("network:exited", other.Output, StringComparison.Ordinal);
        Assert.Contains("bilgi:", other.Output, StringComparison.Ordinal);
    }
}
