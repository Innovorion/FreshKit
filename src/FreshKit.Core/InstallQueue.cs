using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace FreshKit
{
    public class InstallQueue
    {
        readonly Winget _winget;
        readonly Action<string> _openPage;

        readonly GithubInstaller _github;

        public InstallQueue(Winget winget, Action<string> openPage = null, GithubInstaller github = null)
        {
            _github = github;
            _winget = winget;
            _openPage = openPage;
        }

        InstallResult OpenPage(AppEntry app)
        {
            try
            {
                if (_openPage == null) throw new InvalidOperationException("Tarayıcı açılamıyor.");
                _openPage(app.Url);
                return new InstallResult { App = app, Status = InstallStatus.PageOpened, Message = "İndirme sayfası açıldı" };
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                return new InstallResult { App = app, Status = InstallStatus.Failed, Message = "Sayfa açılamadı: " + app.Url };
            }
        }

        /// <summary>One at a time. Cancel lets the running installer finish and starts no more.</summary>
        public async Task<List<InstallResult>> RunAsync(IList<AppEntry> apps, Action<int, AppEntry> started,
            Action<InstallResult> finished, Action<string> line, CancellationToken cancel)
        {
            var results = new List<InstallResult>();
            for (int i = 0; i < apps.Count && !cancel.IsCancellationRequested; i++)
            {
                started?.Invoke(i, apps[i]);
                var app = apps[i];
                var r = app.Source == "web" ? OpenPage(app)
                    : app.Source == "github" && _github != null ? await _github.InstallAsync(app, line)
                    : await _winget.InstallAsync(app, line);
                results.Add(r);
                finished?.Invoke(r);
            }
            return results;
        }
    }
}
