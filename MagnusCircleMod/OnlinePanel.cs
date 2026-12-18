namespace MagnusCircleMod;

public sealed class OnlinePanel : UserControl
{
    private readonly ModLibrary _library;
    private readonly GitHubCatalog _github = new();
    private readonly Action _installedChanged;
    private readonly Action _showInstalled;
    private readonly CancellationTokenSource _cancel = new();
    private readonly TextBox _query = new();
    private readonly ListView _list = new();
    private readonly Label _empty = new();
    private readonly Label _details = new();
    private readonly Label _status = new();
    private readonly Button _download = new();
    private readonly Button _upload = new();
    private readonly Button _refresh = new();
    private readonly Button _signIn = new();
    private readonly Button _signOut = new();
    private readonly Button _submissions = new();
    private CatalogDocument _catalog = new();
    private GitHubAuth? _auth;
    private string? _clientId;
    private bool _canReview;
    private bool _busy;

    public OnlinePanel(ModLibrary library, Action installedChanged, Action showInstalled)
    {
        _library = library;
        _installedChanged = installedChanged;
        _showInstalled = showInstalled;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(243, 244, 246);

        var searchRow = new Panel { Dock = DockStyle.Top, Height = 40 };
        _refresh.Text = "Refresh";
        _refresh.Dock = DockStyle.Right;
        _refresh.Width = 100;
        _refresh.Click += async (_, _) =>
        {
            _clientId = null;
            await ReloadAsync();
        };
        _query.Dock = DockStyle.Fill;
        _query.PlaceholderText = "Search name, description, author";
        _query.Margin = new Padding(0, 4, 8, 4);
        _query.TextChanged += (_, _) => ApplyFilter();
        searchRow.Controls.Add(_query);
        searchRow.Controls.Add(_refresh);

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.Columns.Add("Name", 360);
        _list.Columns.Add("Version", 110);
        _list.Columns.Add("Author", 180);
        _list.SelectedIndexChanged += (_, _) => ShowSelection();

        _empty.Text = "No mods online yet.";
        _empty.ForeColor = Color.FromArgb(90, 98, 110);
        _empty.AutoSize = true;
        _empty.Location = new Point(16, 12);
        _list.Controls.Add(_empty);

        var detailHost = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(4, 4, 4, 0) };
        _details.Dock = DockStyle.Fill;
        _details.ForeColor = Color.FromArgb(55, 62, 72);
        detailHost.Controls.Add(_details);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            Padding = new Padding(0, 6, 0, 0)
        };
        _download.Text = "Download";
        _download.AutoSize = true;
        _download.Height = 32;
        _download.Enabled = false;
        _download.Click += async (_, _) => await DownloadAsync();
        _upload.Text = "Upload zip…";
        _upload.AutoSize = true;
        _upload.Height = 32;
        _upload.Click += async (_, _) => await UploadAsync();
        _signIn.Text = "Sign in";
        _signIn.AutoSize = true;
        _signIn.Height = 32;
        _signIn.Click += async (_, _) => await SignInAsync();
        _signOut.Text = "Sign out";
        _signOut.AutoSize = true;
        _signOut.Height = 32;
        _signOut.Visible = false;
        _signOut.Click += (_, _) => SignOut();
        _submissions.Text = "Submissions";
        _submissions.AutoSize = true;
        _submissions.Height = 32;
        _submissions.Visible = false;
        _submissions.Click += async (_, _) => await ShowSubmissionsAsync();
        buttons.Controls.Add(_download);
        buttons.Controls.Add(_upload);
        buttons.Controls.Add(_signIn);
        buttons.Controls.Add(_signOut);
        buttons.Controls.Add(_submissions);

        var statusHost = new Panel { Dock = DockStyle.Bottom, Height = 28 };
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.FromArgb(55, 62, 72);
        _status.Text = "Search the shared catalog. Downloads install the same way as a zip.";
        statusHost.Controls.Add(_status);

        Controls.Add(_list);
        Controls.Add(detailHost);
        Controls.Add(statusHost);
        Controls.Add(buttons);
        Controls.Add(searchRow);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            await RefreshAccountAsync();
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!IsDisposed)
                _status.Text = ex.Message;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancel.Cancel();
            _github.Dispose();
            _cancel.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task ReloadAsync()
    {
        if (_busy || IsDisposed)
            return;

        SetBusy(true);
        try
        {
            _catalog = await _github.GetCatalogAsync(_cancel.Token);
            if (IsDisposed)
                return;
            ApplyFilter();
            _status.Text = _catalog.Mods.Count == 1 ? "1 mod online." : _catalog.Mods.Count + " mods online.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (IsDisposed)
                return;
            _catalog = new CatalogDocument();
            ApplyFilter();
            _status.Text = ex.Message;
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task DownloadAsync()
    {
        if (_busy || Selected() is not CatalogMod mod)
            return;

        var temp = Path.Combine(Path.GetTempPath(), "mcm-" + Guid.NewGuid().ToString("N") + ".zip");
        SetBusy(true);
        try
        {
            _status.Text = "Downloading " + mod.Name + "…";
            await _github.DownloadToAsync(mod, temp, _cancel.Token);
            if (IsDisposed)
                return;
            var imported = _library.ImportZip(temp);
            _installedChanged();
            _status.Text = imported.Enabled
                ? imported.Name + " is downloaded and turned on."
                : imported.Name + " is downloaded and left off until the game folder is set.";
            _showInstalled();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _status.Text = ex.Message;
                MessageBox.Show(FindForm(), ex.Message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task UploadAsync()
    {
        if (_busy)
            return;

        using var dialog = new OpenFileDialog
        {
            Filter = "Mod zip (*.zip)|*.zip",
            Title = "Upload a mod zip"
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;

        SetBusy(true);
        try
        {
            var auth = await EnsureSignedInAsync();
            if (auth == null || IsDisposed)
                return;

            _status.Text = "Submitting " + Path.GetFileName(dialog.FileName) + "…";
            var fresh = await _github.GetCatalogAsync(_cancel.Token);
            var plan = ModCatalog.CreateSubmission(dialog.FileName, ModCatalog.Serialize(fresh));
            var pull = await _github.SubmitAsync(auth.Token, auth.Login, plan, _cancel.Token);
            if (IsDisposed)
                return;

            var message = plan.Mod.Name + " was submitted as a pull request. It stays out of search until that request is accepted.";
            if (pull.Url.Length > 0)
                message += Environment.NewLine + Environment.NewLine + pull.Url;
            _status.Text = plan.Mod.Name + " was submitted. It stays off this list until the pull request is accepted.";
            MessageBox.Show(FindForm(), message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitHubAuthException ex)
        {
            ForgetSignIn();
            if (!IsDisposed)
                MessageBox.Show(FindForm(), ex.Message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _status.Text = ex.Message;
                MessageBox.Show(FindForm(), ex.Message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task SignInAsync()
    {
        if (_busy || _auth != null)
            return;

        SetBusy(true);
        try
        {
            await EnsureSignedInAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitHubAuthException ex)
        {
            ForgetSignIn();
            if (!IsDisposed)
                MessageBox.Show(FindForm(), ex.Message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(FindForm(), ex.Message, WindowTitle(), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task ShowSubmissionsAsync()
    {
        if (_busy || _auth == null)
            return;

        using var dialog = new SubmissionsForm(_github, _auth.Token);
        dialog.ShowDialog(FindForm());
        if (dialog.AcceptedAny)
        {
            _status.Text = "Accepted. Search may take about a minute to show it.";
            await ReloadAsync();
        }
    }

    private async Task<GitHubAuth?> EnsureSignedInAsync()
    {
        if (_auth != null)
            return _auth;

        var clientId = await ClientIdAsync();
        if (clientId.Length == 0)
            throw new InvalidOperationException("GitHub sign-in is not set up yet. Search and download still work.");

        using var dialog = new DeviceLoginForm(_github, clientId);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || string.IsNullOrEmpty(dialog.AccessToken))
            return null;

        var auth = await _github.IdentifyAsync(dialog.AccessToken, _cancel.Token);
        GitHubAuthStore.Save(_library.Root, auth);
        _auth = auth;
        _canReview = await _github.CanReviewAsync(auth.Token, auth.Login, _cancel.Token);
        if (!IsDisposed)
            ShowAccount();
        return auth;
    }

    private async Task<string> ClientIdAsync()
    {
        if (_clientId != null)
            return _clientId;
        _clientId = await _github.GetClientIdAsync(_cancel.Token);
        return _clientId;
    }

    private async Task RefreshAccountAsync()
    {
        _auth = GitHubAuthStore.Load(_library.Root);
        _canReview = false;
        if (!IsDisposed)
            ShowAccount();
        if (_auth == null)
            return;

        try
        {
            _canReview = await _github.CanReviewAsync(_auth.Token, _auth.Login, _cancel.Token);
        }
        catch (GitHubAuthException)
        {
            ForgetSignIn();
        }
        catch (Exception)
        {
            _canReview = string.Equals(_auth?.Login, ModCatalog.Owner, StringComparison.OrdinalIgnoreCase);
        }

        if (!IsDisposed)
            ShowAccount();
    }

    private void SignOut()
    {
        ForgetSignIn();
        _status.Text = "Signed out.";
    }

    private void ForgetSignIn()
    {
        GitHubAuthStore.Clear(_library.Root);
        _auth = null;
        _canReview = false;
        if (!IsDisposed)
            ShowAccount();
    }

    private void ShowAccount()
    {
        var signedIn = _auth != null;
        _signIn.Text = signedIn ? "Signed in as " + _auth!.Login : "Sign in";
        _signIn.Enabled = !_busy && !signedIn;
        _signOut.Visible = signedIn;
        _submissions.Visible = signedIn && _canReview;
    }

    private void ApplyFilter()
    {
        var selected = Selected()?.Id;
        var matches = ModCatalog.Search(_catalog.Mods, _query.Text);
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var mod in matches)
        {
            var item = new ListViewItem(mod.Name.Length == 0 ? mod.Id : mod.Name) { Tag = mod };
            item.SubItems.Add(mod.Version.Length == 0 ? "—" : mod.Version);
            item.SubItems.Add(mod.Author.Length == 0 ? "—" : mod.Author);
            _list.Items.Add(item);
            if (selected != null && string.Equals(mod.Id, selected, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
            }
        }

        _list.EndUpdate();
        _empty.Visible = _list.Items.Count == 0;
        _empty.Text = string.IsNullOrWhiteSpace(_query.Text) ? "No mods online yet." : "Nothing matches that search.";
        ShowSelection();
    }

    private void ShowSelection()
    {
        _download.Enabled = !_busy && Selected() != null;
        var mod = Selected();
        if (mod == null)
        {
            _details.Text = "Search the shared catalog. A download is installed like a zip you imported.";
            return;
        }

        _details.Text = mod.Description.Length == 0 ? "No description for this mod." : mod.Description;
    }

    private CatalogMod? Selected() =>
        _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as CatalogMod;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UseWaitCursor = busy;
        _download.Enabled = !busy && Selected() != null;
        _upload.Enabled = !busy;
        _refresh.Enabled = !busy;
        _signOut.Enabled = !busy;
        _submissions.Enabled = !busy;
        ShowAccount();
    }

    private string WindowTitle() => FindForm()?.Text ?? "Magnus Circle Mods";
}
