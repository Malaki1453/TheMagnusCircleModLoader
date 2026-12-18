using System.Diagnostics;

namespace MagnusCircleMod;

internal sealed class DeviceLoginForm : Form
{
    private readonly GitHubCatalog _github;
    private readonly string _clientId;
    private readonly CancellationTokenSource _cancel = new();
    private readonly TextBox _code = new();
    private readonly Label _steps = new();
    private readonly Label _status = new();
    private readonly LinkLabel _link = new();
    private readonly Button _open = new();
    private string _openUri = "";

    public DeviceLoginForm(GitHubCatalog github, string clientId)
    {
        _github = github;
        _clientId = clientId;
        AccessToken = null;

        Text = "Sign in with GitHub";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 340);
        Font = new Font("Segoe UI", 10F);

        _steps.Text = "Your browser opens the page below. Sign in to GitHub if it asks, enter this code, choose Continue, then approve Magnus Circle Mods. This window finishes after GitHub accepts.";
        _steps.Location = new Point(20, 16);
        _steps.Size = new Size(480, 72);
        Controls.Add(_steps);

        _link.Text = "https://github.com/login/device";
        _link.Location = new Point(20, 96);
        _link.Size = new Size(480, 24);
        _link.LinkClicked += (_, _) => OpenGitHub();
        Controls.Add(_link);

        _code.ReadOnly = true;
        _code.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
        _code.TextAlign = HorizontalAlignment.Center;
        _code.Location = new Point(20, 128);
        _code.Size = new Size(480, 48);
        _code.Text = "……";
        Controls.Add(_code);

        _status.Location = new Point(20, 184);
        _status.Size = new Size(480, 56);
        _status.ForeColor = Color.FromArgb(55, 62, 72);
        _status.Text = "Getting a code from GitHub…";
        Controls.Add(_status);

        var copy = new Button { Text = "Copy code", Location = new Point(20, 268), Size = new Size(120, 32) };
        copy.Click += (_, _) =>
        {
            if (_code.Text.Length == 0 || _code.Text == "……")
                return;
            Clipboard.SetText(_code.Text);
            _status.Text = "Code copied. Paste it at " + _link.Text + ", then approve Magnus Circle Mods.";
        };

        _open.Text = "Open the page";
        _open.Location = new Point(156, 268);
        _open.Size = new Size(150, 32);
        _open.Enabled = false;
        _open.Click += (_, _) => OpenGitHub();

        var cancel = new Button { Text = "Cancel", Location = new Point(380, 268), Size = new Size(120, 32) };
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.Add(copy);
        Controls.Add(_open);
        Controls.Add(cancel);
        CancelButton = cancel;
        Shown += async (_, _) => await StartAsync();
    }

    public string? AccessToken { get; private set; }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cancel.Cancel();
        base.OnFormClosing(e);
    }

    private async Task StartAsync()
    {
        try
        {
            var start = await _github.StartDeviceLoginAsync(_clientId, _cancel.Token);
            if (IsDisposed)
                return;

            _code.Text = start.UserCode;
            _link.Text = start.VerificationUri;
            _openUri = start.OpenUri;
            _open.Enabled = true;
            _status.Text = "The page is open. Enter " + start.UserCode + " there, choose Continue, then approve Magnus Circle Mods.";
            OpenGitHub();

            var interval = Math.Max(1, start.IntervalSeconds);
            var deadline = DateTime.UtcNow.AddSeconds(start.ExpiresInSeconds);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), _cancel.Token);
                var poll = await _github.PollDeviceLoginAsync(_clientId, start.DeviceCode, _cancel.Token);
                if (IsDisposed)
                    return;
                if (!string.IsNullOrEmpty(poll.AccessToken))
                {
                    AccessToken = poll.AccessToken;
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }

                if (poll.Error == "authorization_pending")
                    continue;
                if (poll.Error == "slow_down")
                {
                    interval = Math.Max(interval + 5, poll.IntervalSeconds ?? interval + 5);
                    continue;
                }

                _status.Text = poll.Error switch
                {
                    "access_denied" => "GitHub sign-in was declined.",
                    "expired_token" => "That code expired. Close this window and try again.",
                    _ => "GitHub sign-in did not finish. The page is " + _link.Text + "."
                };
                return;
            }

            if (!IsDisposed)
                _status.Text = "That code expired. Close this window and try again.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsDisposed)
                return;
            if (ex.Message.Contains("Device Flow", StringComparison.OrdinalIgnoreCase))
            {
                _steps.Text = "GitHub will not give a code until Device Flow is turned on. Open the app settings below, choose Magnus Circle Mods, and check Enable Device Flow. Then click Sign in again.";
                _link.Text = "https://github.com/settings/developers";
                _openUri = _link.Text;
                _open.Text = "Open app settings";
                _open.Enabled = true;
                _status.Text = "Turn on Enable Device Flow, then try Sign in again.";
                OpenGitHub();
                return;
            }

            _status.Text = ex.Message;
        }
    }

    private void OpenGitHub()
    {
        var target = _openUri.Length == 0 ? _link.Text : _openUri;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            _status.Text = "Open https://github.com/login/device and enter the code shown here.";
            return;
        }

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
    }
}
