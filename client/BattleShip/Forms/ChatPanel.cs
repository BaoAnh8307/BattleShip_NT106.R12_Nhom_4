using System.ComponentModel;
using BattleShip.App;
using BattleShip.Network;

namespace BattleShip.Forms;

internal sealed class ChatPanel : UserControl
{
    private readonly RichTextBox _transcript = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        DetectUrls = false,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        ScrollBars = RichTextBoxScrollBars.Vertical,
        TabStop = false,
        Margin = new Padding(0, 0, 0, 8)
    };
    private readonly TextBox _input = Theme.Input();
    private readonly Button _send = Theme.PrimaryButton("Gửi");
    private readonly Label _error = Theme.Status();
    private readonly SortedList<long, ChatMessage> _messages = new();
    private readonly int? _historyLimit;
    private bool _canSend;
    private bool _sending;

    public ChatPanel(string title, int? historyLimit = null)
    {
        _historyLimit = historyLimit;
        BackColor = Theme.Background;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var heading = Theme.Heading(title, 14);
        heading.AutoSize = true;
        heading.Anchor = AnchorStyles.Left;
        heading.TextAlign = ContentAlignment.MiddleLeft;
        heading.Margin = new Padding(0, 0, 0, 8);

        var composer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        composer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        composer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        composer.Size = Size.Empty;
        _input.MaxLength = ChatMessage.MaxLength;
        _input.PlaceholderText = "Nhập tin nhắn…";
        _input.Width = 0;
        _input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _input.Margin = new Padding(0, 0, 8, 0);
        _send.Dock = DockStyle.Fill;
        _send.Size = Size.Empty;
        _send.Margin = new Padding(0, 1, 0, 1);
        composer.Controls.Add(_input, 0, 0);
        composer.Controls.Add(_send, 1, 0);

        _error.Visible = false;
        _error.AutoSize = true;
        _error.Dock = DockStyle.Top;
        _error.TextAlign = ContentAlignment.MiddleLeft;
        layout.SizeChanged += (_, _) =>
            _error.MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width), 0);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(_transcript, 0, 1);
        layout.Controls.Add(composer, 0, 2);
        layout.Controls.Add(_error, 0, 3);
        Controls.Add(layout);

        _input.TextChanged += (_, _) => UpdateComposer();
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await SubmitAsync();
        };
        _send.Click += async (_, _) => await SubmitAsync();
        UpdateComposer();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<string, Task>? SendAsync { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool CanSend
    {
        get => _canSend;
        set
        {
            _canSend = value;
            UpdateComposer();
        }
    }

    public void AddMessage(ChatMessage message)
    {
        if (_messages.ContainsKey(message.Id)) return;
        _messages.Add(message.Id, message);
        if (_historyLimit is null && _messages.Keys[_messages.Count - 1] == message.Id)
        {
            _transcript.AppendText(Format(message));
            ScrollToLatest();
            return;
        }
        RenderMessages();
    }

    public void AddHistory(IEnumerable<ChatMessage> messages)
    {
        foreach (var message in messages)
            _messages.TryAdd(message.Id, message);
        RenderMessages();
    }

    private void RenderMessages()
    {
        if (_historyLimit is int limit)
        {
            while (_messages.Count > limit)
                _messages.RemoveAt(0);
        }
        _transcript.Text = string.Concat(_messages.Values.Select(Format));
        ScrollToLatest();
    }

    private static string Format(ChatMessage message) => $"{message.Sender}: {message.Text}{Environment.NewLine}";

    private void ScrollToLatest()
    {
        _transcript.SelectionStart = _transcript.TextLength;
        _transcript.ScrollToCaret();
    }

    public void ShowError(string message)
    {
        Theme.ShowError(_error, message);
        _error.Visible = true;
    }

    private void UpdateComposer()
    {
        _input.Enabled = _canSend && !_sending;
        _send.Enabled = _input.Enabled && !string.IsNullOrWhiteSpace(_input.Text);
    }

    private async Task SubmitAsync()
    {
        if (!_send.Enabled || SendAsync is not { } send) return;
        _sending = true;
        _error.Visible = false;
        UpdateComposer();
        try
        {
            await send(_input.Text.Trim());
            if (!IsDisposed) _input.Clear();
        }
        catch (Exception ex)
        {
            if (!IsDisposed) ShowError(ErrorTexts.FromException(ex, AppSession.Config));
        }
        finally
        {
            if (!IsDisposed)
            {
                _sending = false;
                UpdateComposer();
                if (_input.Enabled) _input.Focus();
            }
        }
    }
}
