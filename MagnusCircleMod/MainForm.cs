using System.Diagnostics;

namespace MagnusCircleMod;

public sealed class MainForm : Form
{
    private readonly ModLibrary _library;
    private readonly TextBox _gamePath = new();
    private readonly Label _loaderStatus = new();
    private readonly ListView _mods = new();
    private readonly Label _details = new();
    private readonly Label _empty = new();
    private readonly Button _remove = new();
    private readonly Button _play = new();
    private string _launchReason = "";
    private bool _filling;
    private bool _installing;

    public MainForm()
        : this(new ModLibrary(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MagnusCircleModManager")))
    {
    }

    public MainForm(ModLibrary library)
    {
        _library = library;
        Text = "Magnus Circle Mods";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(760, 480);
        ClientSize = new Size(880, 560);
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.FromArgb(243, 244, 246);

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = Color.FromArgb(27, 40, 56)
        };
        header.Controls.Add(new Label
        {
            Text = "Magnus Circle Mods",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(20, 12)
        });
        header.Controls.Add(new Label
        {
            Text = "BepInEx installs itself when it is missing. Online searches the shared catalog.",
            ForeColor = Color.FromArgb(198, 208, 220),
            AutoSize = true,
            MaximumSize = new Size(820, 0),
            Location = new Point(22, 42)
        });

        var pathRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(16, 8, 16, 4)
        };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        pathRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        pathRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        var pathLabel = new Label
        {
            Text = "Game folder",
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        _loaderStatus.AutoSize = true;
        _loaderStatus.Margin = new Padding(16, 4, 0, 0);
        var titleLine = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0)
        };
        titleLine.Controls.Add(pathLabel);
        titleLine.Controls.Add(_loaderStatus);
        _gamePath.Dock = DockStyle.Fill;
        _gamePath.ReadOnly = true;
        _gamePath.Margin = new Padding(0, 2, 8, 0);
        var browse = new Button
        {
            Text = "Browse…",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 0, 0)
        };
        browse.Click += OnBrowse;
        pathRow.Controls.Add(titleLine, 0, 0);
        pathRow.SetColumnSpan(titleLine, 2);
        pathRow.Controls.Add(_gamePath, 0, 1);
        pathRow.Controls.Add(browse, 1, 1);

        _mods.Dock = DockStyle.Fill;
        _mods.View = View.Details;
        _mods.CheckBoxes = true;
        _mods.FullRowSelect = true;
        _mods.GridLines = false;
        _mods.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _mods.Columns.Add("Name", 360);
        _mods.Columns.Add("Version", 110);
        _mods.Columns.Add("Author", 180);
        _mods.ItemCheck += OnItemCheck;
        _mods.SelectedIndexChanged += (_, _) => ShowDetails();

        _empty.Text = "No mods yet. Import a zip, or download one from Online.";
        _empty.ForeColor = Color.FromArgb(90, 98, 110);
        _empty.AutoSize = true;
        _empty.Location = new Point(24, 16);
        _mods.Controls.Add(_empty);

        var detailHost = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(16, 8, 16, 8)
        };
        _details.Dock = DockStyle.Fill;
        _details.ForeColor = Color.FromArgb(55, 62, 72);
        detailHost.Controls.Add(_details);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Padding = new Padding(12, 8, 12, 8),
            FlowDirection = FlowDirection.LeftToRight
        };
        _play.Text = "Play";
        _play.AutoSize = true;
        _play.Height = 32;
        _play.Padding = new Padding(14, 0, 14, 0);
        _play.BackColor = Color.FromArgb(46, 125, 70);
        _play.ForeColor = Color.White;
        _play.FlatStyle = FlatStyle.Flat;
        _play.FlatAppearance.BorderSize = 0;
        _play.Click += OnPlay;
        var import = new Button { Text = "Import zip…", AutoSize = true, Height = 32 };
        import.Click += OnImport;
        _remove.Text = "Remove";
        _remove.AutoSize = true;
        _remove.Height = 32;
        _remove.Click += OnRemove;
        var openPlugins = new Button { Text = "Open plugins folder", AutoSize = true, Height = 32 };
        openPlugins.Click += (_, _) => OpenPlugins();
        buttons.Controls.Add(_play);
        buttons.Controls.Add(import);
        buttons.Controls.Add(_remove);
        buttons.Controls.Add(openPlugins);

        var installed = new TabPage("Installed") { BackColor = Color.FromArgb(243, 244, 246) };
        installed.Controls.Add(_mods);
        var onlinePage = new TabPage("Online") { BackColor = Color.FromArgb(243, 244, 246) };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        onlinePage.Controls.Add(new OnlinePanel(_library, RefreshAll, () => tabs.SelectedTab = installed) { Dock = DockStyle.Fill });
        tabs.TabPages.Add(installed);
        tabs.TabPages.Add(onlinePage);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 16, 0) };
        body.Controls.Add(tabs);

        Controls.Add(body);
        Controls.Add(detailHost);
        Controls.Add(buttons);
        Controls.Add(pathRow);
        Controls.Add(header);

        Load += async (_, _) =>
        {
            if (string.IsNullOrEmpty(_library.GamePath))
            {
                var found = GameLocator.Find();
                if (found != null)
                {
                    try
                    {
                        _library.SetGamePath(found);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }

            RefreshAll();
            if (_library.LoadWarning != null)
                MessageBox.Show(this, _library.LoadWarning, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            await EnsureLoaderAsync();
        };
    }

    private async Task EnsureLoaderAsync()
    {
        if (_installing)
            return;
        if (GameLaunch.Check(_library.GamePath).Block != LaunchBlock.NotInstalled)
            return;

        _installing = true;
        _play.Enabled = false;
        try
        {
            var progress = new Progress<string>(text =>
            {
                _loaderStatus.Text = text;
                _loaderStatus.ForeColor = Color.FromArgb(140, 70, 40);
                _launchReason = text;
                if (_mods.SelectedItems.Count == 0)
                    _details.Text = text;
            });
            await BepInExInstaller.InstallAsync(_library.GamePath, progress);
            RefreshAll();
        }
        catch (Exception ex)
        {
            RefreshAll();
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _installing = false;
        }
    }

    private void RefreshAll()
    {
        _gamePath.Text = _library.GamePath;
        var launch = GameLaunch.Check(_library.GamePath);
        _launchReason = launch.Reason;
        _play.Enabled = launch.CanLaunch;
        _play.BackColor = launch.CanLaunch ? Color.FromArgb(46, 125, 70) : Color.FromArgb(180, 186, 194);
        _play.ForeColor = launch.CanLaunch ? Color.White : Color.FromArgb(80, 86, 94);
        if (string.IsNullOrEmpty(_library.GamePath))
        {
            _loaderStatus.Text = "Game folder not set";
            _loaderStatus.ForeColor = Color.FromArgb(140, 70, 40);
        }
        else if (launch.CanLaunch)
        {
            _loaderStatus.Text = "Mod loader is on";
            _loaderStatus.ForeColor = Color.FromArgb(30, 110, 60);
        }
        else
        {
            _loaderStatus.Text = "Mod loader is off";
            _loaderStatus.ForeColor = Color.FromArgb(140, 70, 40);
        }

        _filling = true;
        _mods.BeginUpdate();
        _mods.Items.Clear();
        foreach (var mod in _library.Mods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            var item = new ListViewItem(mod.Name) { Tag = mod.Id, Checked = mod.Enabled };
            item.SubItems.Add(mod.Version.Length == 0 ? "—" : mod.Version);
            item.SubItems.Add(mod.Author.Length == 0 ? "—" : mod.Author);
            _mods.Items.Add(item);
        }

        _mods.EndUpdate();
        _filling = false;
        _empty.Visible = _mods.Items.Count == 0;
        _remove.Enabled = false;
        ShowDetails();
    }

    private void ShowDetails()
    {
        _remove.Enabled = _mods.SelectedItems.Count > 0;
        if (_mods.SelectedItems.Count == 0)
        {
            _details.Text = _launchReason;
            return;
        }

        var id = _mods.SelectedItems[0].Tag as string;
        var mod = _library.Mods.FirstOrDefault(m => m.Id == id);
        _details.Text = mod == null || mod.Description.Length == 0
            ? "No description in this zip."
            : mod.Description;
    }

    private void OnPlay(object? sender, EventArgs e)
    {
        try
        {
            GameLaunch.Start(_library.GamePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_filling)
            return;

        var id = _mods.Items[e.Index].Tag as string;
        if (id == null)
            return;

        var enable = e.NewValue == CheckState.Checked;
        try
        {
            _library.SetEnabled(id, enable);
        }
        catch (Exception ex)
        {
            e.NewValue = e.CurrentValue;
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnImport(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Mod zip (*.zip)|*.zip",
            Title = "Import a mod zip"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var mod = _library.ImportZip(dialog.FileName);
            RefreshAll();
            SelectMod(mod.Id);
            if (!mod.Enabled && string.IsNullOrEmpty(_library.GamePath))
            {
                MessageBox.Show(
                    this,
                    mod.Name + " was imported and left off. Choose the The Magus Circle folder, then check it.",
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            RefreshAll();
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnRemove(object? sender, EventArgs e)
    {
        if (_mods.SelectedItems.Count == 0)
            return;
        var item = _mods.SelectedItems[0];
        var id = item.Tag as string;
        if (id == null)
            return;

        var answer = MessageBox.Show(
            this,
            "Remove " + item.Text + "? Its files will be taken out of the game folder.",
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question);
        if (answer != DialogResult.OK)
            return;

        try
        {
            _library.Remove(id);
            RefreshAll();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void OnBrowse(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select the folder that contains The Magus Circle.exe",
            UseDescriptionForTitle = true
        };
        if (Directory.Exists(_library.GamePath))
            dialog.SelectedPath = _library.GamePath;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            _library.SetGamePath(dialog.SelectedPath);
            RefreshAll();
            await EnsureLoaderAsync();
        }
        catch (Exception ex)
        {
            RefreshAll();
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenPlugins()
    {
        var game = _library.GamePath;
        if (string.IsNullOrEmpty(game) || !Directory.Exists(game))
        {
            MessageBox.Show(this, "Choose the The Magus Circle folder first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var plugins = Path.Combine(game, "BepInEx", "plugins");
        Directory.CreateDirectory(plugins);
        Process.Start(new ProcessStartInfo
        {
            FileName = plugins,
            UseShellExecute = true
        });
    }

    private void SelectMod(string id)
    {
        foreach (ListViewItem item in _mods.Items)
        {
            if (!string.Equals(item.Tag as string, id, StringComparison.OrdinalIgnoreCase))
                continue;
            item.Selected = true;
            item.Focused = true;
            item.EnsureVisible();
            break;
        }
    }
}
