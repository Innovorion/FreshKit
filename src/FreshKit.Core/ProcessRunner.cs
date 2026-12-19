using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace FreshKit
{
    public interface IProcessRunner
    {
        Task<int> RunAsync(string file, string args, Action<string> onLine);
    }

    public class ProcessRunner : IProcessRunner
    {
        public Task<int> RunAsync(string file, string args, Action<string> onLine) => Task.Run(() =>
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (s, e) => { if (e.Data != null) onLine?.Invoke(e.Data); };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                return p.ExitCode;
            }
        });
    }
}
