namespace MagnusCircleMod;

internal sealed class SubmissionsForm : Form
{
    private readonly GitHubCatalog _github;
    private readonly string _token;
    private readonly ListView _list = new();
    private readonly Label _empty = new();
    private readonly Label _status = new();
    private readonly Button _accept = new();
    private bool _busy;

    public SubmissionsForm(GitHubCatalog github, string token)
    {
        _github = github;
        _token = token;
        Text = "Submissions";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 10F);
        ClientSize = new Size(640, 420);

        var intro = new Label
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(12, 10, 12, 0),
            Text = "Accepting merges the pull request. The mod then shows up in search."
        };

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.Columns.Add("Mod", 360);
        _list.Columns.Add("From", 180);
        _list.SelectedIndexChanged += (_, _) => _accept.Enabled = !_busy && _list.SelectedItems.Count > 0;

        _empty.Text = "No submissions waiting.";
        _empty.ForeColor = Color.FromArgb(90, 98, 110);
        _empty.AutoSize = true;
        _empty.Location = new Point(16, 12);
        _list.Controls.Add(_empty);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Padding = new Padding(12, 8, 12, 8)
        };
        _accept.Text = "Accept";
        _accept.AutoSize = true;
        _accept.Height = 32;
        _accept.Enabled = false;
        _accept.Click += async (_, _) => await AcceptAsync();
        var close = new Button { Text = "Close", AutoSize = true, Height = 32 };
        close.Click += (_, _) => Close();
        buttons.Controls.Add(_accept);
        buttons.Controls.Add(close);

        var statusHost = new Panel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(16, 4, 16, 4) };
        _status.Dock = DockStyle.Fill;
        _status.ForeColor = Color.FromArgb(55, 62, 72);
        statusHost.Controls.Add(_status);

        Controls.Add(_list);
        Controls.Add(statusHost);
        Controls.Add(buttons);
        Controls.Add(intro);
        Shown += async (_, _) => await LoadAsync();
    }

    public bool AcceptedAny { get; private set; }

    private async Task LoadAsync()
    {
        if (_busy)
            return;
        _busy = true;
        _accept.Enabled = false;
        try
        {
            var submissions = await _github.ListSubmissionsAsync(_token, CancellationToken.None);
            if (IsDisposed)
                return;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var submission in submissions)
            {
                var item = new ListViewItem(submission.Title.Length == 0 ? submission.Branch : submission.Title)
                {
                    Tag = submission
                };
                item.SubItems.Add(submission.Author.Length == 0 ? "—" : submission.Author);
                _list.Items.Add(item);
            }

            _list.EndUpdate();
            _empty.Visible = _list.Items.Count == 0;
            _status.Text = _list.Items.Count == 0 ? "No submissions waiting." : "";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                _status.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            if (!IsDisposed)
                _accept.Enabled = _list.SelectedItems.Count > 0;
        }
    }

    private async Task AcceptAsync()
    {
        if (_busy || _list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not OpenSubmission submission)
            return;

        var answer = MessageBox.Show(
            this,
            "Accept " + _list.SelectedItems[0].Text + "? It joins the catalog when the pull request merges.",
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question);
        if (answer != DialogResult.OK)
            return;

        _busy = true;
        _accept.Enabled = false;
        try
        {
            await _github.MergeAsync(_token, submission.Number, CancellationToken.None);
            if (IsDisposed)
                return;
            AcceptedAny = true;
            _list.Items.Remove(_list.SelectedItems[0]);
            _empty.Visible = _list.Items.Count == 0;
            _status.Text = "Accepted. Search may take about a minute to show it.";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            if (!IsDisposed)
                _accept.Enabled = _list.SelectedItems.Count > 0;
        }
    }
}
