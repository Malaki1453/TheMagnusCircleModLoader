using System.Diagnostics;

namespace MagnusCircleMod;

internal sealed class DeviceLoginForm : Form
{
    private readonly GitHubCatalog _github;
    private readonly string _clientId;
    private readonly CancellationTokenSource _cancel = new();
    private readonly TextBox _code = new();
    private readonly Label _status = new();
    private readonly Button _open = new();
    private string _uri = "";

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
        ClientSize = new Size(460, 250);
        Font = new Font("Segoe UI", 10F);

        Controls.Add(new Label
        {
            Text = "Enter this code at GitHub. The upload stays a pull request until it is accepted.",
            Location = new Point(20, 16),
            Size = new Size(420, 40)
        });

        _code.ReadOnly = true;
        _code.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
        _code.TextAlign = HorizontalAlignment.Center;
        _code.Location = new Point(20, 64);
        _code.Size = new Size(420, 48);
        _code.Text = "……";
        Controls.Add(_code);

        _status.Location = new Point(20, 122);
        _status.Size = new Size(420, 40);
        _status.ForeColor = Color.FromArgb(55, 62, 72);
        _status.Text = "Waiting for GitHub…";
        Controls.Add(_status);

        var copy = new Button { Text = "Copy code", Location = new Point(20, 190), Size = new Size(120, 32) };
        copy.Click += (_, _) =>
        {
            if (_code.Text.Length == 0 || _code.Text == "……")
                return;
            Clipboard.SetText(_code.Text);
            _status.Text = "Code copied.";
        };

        _open.Text = "Open GitHub";
        _open.Location = new Point(150, 190);
        _open.Size = new Size(130, 32);
        _open.Enabled = false;
        _open.Click += (_, _) => OpenGitHub();

        var cancel = new Button { Text = "Cancel", Location = new Point(320, 190), Size = new Size(120, 32) };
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
            _uri = start.VerificationUri;
            _open.Enabled = true;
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
                    _ => "GitHub sign-in did not finish."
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
            if (!IsDisposed)
                _status.Text = ex.Message;
        }
    }

    private void OpenGitHub()
    {
        if (!Uri.TryCreate(_uri, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            _status.Text = "GitHub did not return a sign-in page.";
            return;
        }

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
    }
}
