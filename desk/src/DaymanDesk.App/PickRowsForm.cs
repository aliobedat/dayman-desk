using System.Drawing.Drawing2D;
using System.Globalization;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: the owner's own receipt, line by line. He taps the line of the total, then the line of the invoice number, or says
/// that the paper has none. The two boxes above show what the reader would take from those lines, so he saves what he sees.
/// </summary>
sealed class PickRowsForm : Form
{
    readonly ReceiptRecord _paper;
    readonly DeskAgent _agent;
    readonly IReadOnlyList<string> _lines;
    readonly Field _total = new("المجموع"), _number = new("رقم الفاتورة");
    readonly Label _hint = Ui.Text("", Ui.Large, Ui.Ink2);
    readonly ListBox _list = new()
    {
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Ui.Px(32), Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None,
        Font = new Font("Consolas", 11.5f), RightToLeft = RightToLeft.Yes, Cursor = Cursors.Hand,
    };
    readonly RoundButton _save = Ui.Primary("حفظ"), _none = Ui.Secondary("لا يوجد رقم على الفاتورة"), _type = Ui.Secondary("الرقم مقروء خطأ؟ اكتبه"), _cancel = Ui.Secondary("إلغاء");
    Field _active;
    int _totalRow, _numberRow;
    bool _noNumber;
    /// <summary>He was told that his own papers say otherwise, and has not changed what he typed since.</summary>
    bool _warned;
    readonly bool _arabic;

    public PickRowsForm(ReceiptRecord paper, DeskAgent agent)
    {
        _paper = paper;
        _agent = agent;
        _lines = paper.Page!.Lines;
        _arabic = _lines.Count(l => l.Any(TextNormalizer.IsArabicLetter)) * 2 >= _lines.Count(l => l.Any(char.IsLetter));
        var r = paper.Result ?? new ReadResult();
        bool total = r.Total is > 0;
        _totalRow = total ? r.TotalRow : -1;
        _total.Value = total ? Money(r.Total!.Value) : null;
        // A number known from before (the same receipt printed twice) comes without its row: the one line that has it.
        _numberRow = r.InvoiceMade || r.InvoiceNo == null ? -1 : r.InvoiceRow >= 0 ? r.InvoiceRow : OnlyLine(r.InvoiceNo);
        _number.Value = _numberRow >= 0 ? r.InvoiceNo : null;
        _active = _totalRow >= 0 && _numberRow < 0 ? _number : _total;

        Text = "أرقام الفاتورة";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = Ui.Body;
        BackColor = Ui.Canvas;
        ClientSize = new Size(Ui.Px(700), Ui.Px(690));
        MinimumSize = new Size(Ui.Px(560), Ui.Px(440));
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        Icon = AppIcon.Value;
        Load += (_, _) =>
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (Width <= wa.Width && Height <= wa.Height) return;
            MinimumSize = Size.Empty;
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
        };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Ui.Canvas, Padding = new Padding(20, 14, 20, 0) };
        top.Controls.Add(Ui.Text(total ? "أرِنا الرقمين الصحيحين" : "وصلت فاتورة بشكل جديد علينا", Ui.Title));
        var sub = Ui.Text("مرة واحدة فقط: بعدها يقرأ دايماً ديسك فواتيرك وحده.", Ui.Large, Ui.Muted);
        sub.Margin = new Padding(4, 0, 4, 8);
        top.Controls.Add(sub);
        // The two boxes, together as wide as the receipt under them.
        var fields = new TableLayoutPanel { Dock = DockStyle.Top, Height = Ui.Px(92), ColumnCount = 2, RowCount = 1, BackColor = Ui.Canvas, Padding = new Padding(14, 0, 14, 0) };
        foreach (var f in new[] { _total, _number })
        {
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            f.Dock = DockStyle.Fill;
            f.Margin = new Padding(6, 2, 6, 2);
            fields.Controls.Add(f);
        }
        var hint = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = Ui.Canvas, Padding = new Padding(20, 6, 20, 6) };
        _hint.Margin = new Padding(4, 0, 4, 0);
        hint.Controls.Add(_hint);

        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 0, 20, 4), BackColor = Ui.Canvas };
        var paperCard = new Card("", 0) { Dock = DockStyle.Fill, AutoSize = false, MinimumSize = Size.Empty, MaximumSize = Size.Empty, Padding = new Padding(12, 10, 12, 12) };
        paperCard.Controls.Clear();
        paperCard.Controls.Add(_list);
        host.Controls.Add(paperCard);
        foreach (var l in _lines) _list.Items.Add(l);

        foreach (var b in new[] { _save, _type, _none, _cancel }) { b.Font = Ui.Heading; b.MinimumSize = new Size(Ui.Px(110), Ui.Px(46)); }
        var bottom = Ui.Row(_save, _type, _none, _cancel);
        bottom.Dock = DockStyle.Bottom;
        bottom.BackColor = Ui.Canvas;
        bottom.Padding = new Padding(20, 6, 20, 14);

        Controls.Add(host);
        Controls.Add(bottom);
        Controls.Add(hint);
        Controls.Add(fields);
        Controls.Add(top);
        CancelButton = _cancel;
        _cancel.DialogResult = DialogResult.Cancel;

        _list.DrawItem += DrawLine;
        _list.MouseClick += (_, e) => Tap(_list.IndexFromPoint(e.Location));
        _list.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; Tap(_list.SelectedIndex); } };
        _total.Click += (_, _) => Activate(_total);
        _number.Click += (_, _) => Activate(_number);
        _none.Click += (_, _) =>
        {
            _noNumber = true;
            _numberRow = -1;
            _number.Value = "لا يوجد";
            Activate(_totalRow < 0 ? _total : _number);
        };
        _type.Click += (_, _) => Type();
        foreach (var f in new[] { _total, _number }) f.Typed += () => { _warned = false; Activate(f); };
        _save.Click += async (_, _) => await SaveAsync();
        int show = Math.Max(_totalRow, 0);
        Shown += (_, _) => { _list.TopIndex = Math.Max(0, show - 8); _list.Focus(); };
        Activate(_active);
        Ui.LatinDigits(this);
    }

    static string Money(decimal v) => v.ToString("0.00#", CultureInfo.InvariantCulture);

    int OnlyLine(string number)
    {
        var at = Enumerable.Range(0, _lines.Count).Where(i => TextNormalizer.Normalize(_lines[i], lower: false).Contains(number)).ToList();
        return at.Count == 1 ? at[0] : -1;
    }

    void Activate(Field field, string? instead = null)
    {
        _active = field;
        _total.Active = field == _total;
        _number.Active = field == _number;
        _save.Enabled = _totalRow >= 0 && (_numberRow >= 0 || _noNumber);
        _hint.ForeColor = instead == null ? Ui.Ink2 : Ui.Danger;
        _hint.Text = Ui.Latin(instead ?? (_active == _total && _totalRow < 0 ? "اضغط في الفاتورة على سطر المجموع النهائي الذي يدفعه الزبون."
            : _active == _number && _numberRow < 0 && !_noNumber ? "اضغط الآن على سطر رقم الفاتورة."
            : _save.Enabled ? "إن كان الرقمان صحيحين فاضغط «حفظ». لتغيير أحدهما اضغط عليه، ثم على سطره."
            : _totalRow < 0 ? "اضغط على «المجموع»، ثم على سطره في الفاتورة." : "اضغط على «رقم الفاتورة»، ثم على سطره في الفاتورة."));
        _list.Invalidate();
    }

    void Tap(int row)
    {
        if (row < 0 || row >= _lines.Count) return;
        if (_active == _total)
        {
            var r = _agent.Try(_paper, -1, row);
            if (r.Total is not > 0) { Activate(_total, "لا يوجد مبلغ في هذا السطر. اضغط على سطر المجموع النهائي."); return; }
            // The receipt's own arithmetic may name another row (he tapped the total before tax): that one is marked, and he sees why.
            bool other = r.TotalRow >= 0 && r.TotalRow != row;
            _totalRow = other ? r.TotalRow : row;
            _total.Value = Money(r.Total.Value);
            if (_numberRow == _totalRow) { _numberRow = -1; _number.Value = null; }
            Activate(_numberRow < 0 && !_noNumber ? _number : _total, other ? $"هذا ليس المبلغ النهائي: حساب الفاتورة يعطي {_total.Value}." : null);
            return;
        }
        if (_totalRow < 0) { Activate(_total); return; }
        var n = row == _totalRow ? new ReadResult() : _agent.Try(_paper, row, _totalRow);
        if (n.InvoiceNo == null || n.InvoiceMade)
        {
            Activate(_number, "لم نجد رقم فاتورة في هذا السطر. إن لم يكن على الورقة رقم فاضغط «لا يوجد رقم على الفاتورة».");
            return;
        }
        _numberRow = row;
        _noNumber = false;
        _number.Value = n.InvoiceNo;
        Activate(_number);
    }

    /// <summary>The line is right and the picture of its digits was read wrong: he types what his paper says.</summary>
    void Type()
    {
        if (_active == _total ? _totalRow < 0 : _numberRow < 0) { Activate(_active); return; }
        _active.Edit(money: _active == _total);
    }

    async Task SaveAsync()
    {
        _total.Finish();
        _number.Finish();
        string? reason;
        if (_total.HasTyped || _number.HasTyped)
        {
            if (!decimal.TryParse(Ui.Latin(_total.Value ?? "").Replace('٫', '.').Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total) || total <= 0) { Activate(_total, "اكتب المجموع أرقاماً، مثل 12.350"); return; }
            _save.Enabled = false;
            reason = await _agent.TellPaperAsync(_paper, _noNumber ? -1 : _numberRow, _noNumber ? null : Ui.Latin(_number.Value ?? ""), _totalRow, total, _warned);
            if (IsDisposed) return;
            _warned = reason == DeskAgent.LookAgain;
        }
        else reason = _agent.TeachPaper(_paper, _noNumber ? -1 : _numberRow, _totalRow);
        if (reason != null) { Activate(_active, reason); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    void DrawLine(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _lines.Count) return;
        bool total = e.Index == _totalRow, number = e.Index == _numberRow;
        using (var b = new SolidBrush(total ? Ui.SuccessBg : number ? Ui.WarningBg : Ui.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
        var r = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
        const TextFormatFlags one = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        string? tag = total ? "المجموع" : number ? "رقم الفاتورة" : null;
        int tagWidth = 0;
        if (tag != null)
        {
            // A word, not colour alone, on the left edge; the line keeps the rest.
            tagWidth = TextRenderer.MeasureText(tag, Ui.Strong).Width + 16;
            TextRenderer.DrawText(e.Graphics, tag, Ui.Strong, new Rectangle(r.X, r.Y, tagWidth, r.Height), total ? Ui.Success : Ui.Warning, one | TextFormatFlags.RightToLeft | TextFormatFlags.Left);
        }
        // An Arabic line from the right, a Latin one from the left, one without letters as most of the paper.
        string line = _lines[e.Index];
        bool arabic = line.Any(TextNormalizer.IsArabicLetter), right = arabic || _arabic && !line.Any(char.IsLetter);
        TextRenderer.DrawText(e.Graphics, Ui.Latin(line), arabic ? Ui.Large : _list.Font, new Rectangle(r.X + tagWidth, r.Y, r.Width - tagWidth, r.Height), Ui.Ink,
            one | TextFormatFlags.EndEllipsis | (arabic ? TextFormatFlags.RightToLeft : 0) | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        if (_list.Focused && (e.State & DrawItemState.Selected) != 0)
        {
            using var pen = new Pen(Ui.ControlLine) { DashStyle = DashStyle.Dot };
            e.Graphics.DrawRectangle(pen, e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 3, e.Bounds.Height - 3);
        }
    }

    /// <summary>--screenshots: as if he had tapped this line.</summary>
    internal void TapForPreview(int row) => Tap(row);

    /// <summary>One of the two numbers: what the reader takes, large. A tap makes it the one the next line is for.</summary>
    sealed class Field : Control
    {
        readonly string _name;
        string? _value;
        bool _active;

        public Field(string name)
        {
            _name = name;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
        }

        public string? Value { get => _value; set { _value = value; HasTyped = false; Invalidate(); } }
        /// <summary>He wrote this value himself.</summary>
        public bool HasTyped { get; private set; }
        public event Action? Typed;
        TextBox? _box;

        /// <summary>The value in a box he can write in; Enter or leaving it takes what he wrote, Escape leaves it as it was.</summary>
        public void Edit(bool money)
        {
            if (_box != null) return;
            int top = Ui.Px(32);
            _box = new TextBox { Text = Ui.Latin(_value ?? ""), Font = Ui.BigNumber, TextAlign = HorizontalAlignment.Center, BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 40, BackColor = Ui.Surface, ForeColor = Ui.Ink, AccessibleName = _name };
            _box.SetBounds(Ui.Px(14), top, Width - Ui.Px(28), Height - top - Ui.Px(6));
            _box.KeyPress += (_, e) => { if (money && !char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && ".,٫".IndexOf(e.KeyChar) < 0) e.Handled = true; };
            _box.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Finish(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
            };
            _box.Leave += (_, _) => Finish();
            Controls.Add(_box);
            _box.SelectAll();
            _box.Focus();
        }

        void Close()
        {
            var box = _box;
            _box = null;
            if (box == null) return;
            Controls.Remove(box);
            box.Dispose();
            Invalidate();
        }

        public void Finish()
        {
            if (_box == null) return;
            string text = Ui.Latin(_box.Text.Trim());
            Close();
            if (text.Length == 0 || text == Ui.Latin(_value ?? "")) return;
            (_value, HasTyped) = (text, true);
            Invalidate();
            Typed?.Invoke();
        }
        public bool Active { set { _active = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ui.BackOf(Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Ui.Round(new RectangleF(1.5f, 1.5f, Width - 4, Height - 4), 14))
            {
                using (var b = new SolidBrush(Ui.Surface)) g.FillPath(b, path);
                using var pen = new Pen(_active ? Ui.Accent : Ui.ControlLine, _active ? 2.5f : 1f);
                g.DrawPath(pen, path);
            }
            const TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            int top = Ui.Px(32);
            TextRenderer.DrawText(g, _name, Ui.Strong, new Rectangle(8, Ui.Px(4), Width - 16, top - Ui.Px(4)), Ui.Muted, f | TextFormatFlags.RightToLeft);
            var under = new Rectangle(8, top - Ui.Px(2), Width - 16, Height - top - Ui.Px(4));
            if (_value == null) TextRenderer.DrawText(g, "اضغط على سطره", Ui.Large, under, Ui.Subtle, f | TextFormatFlags.RightToLeft);
            else TextRenderer.DrawText(g, Ui.Latin(_value), Ui.BigNumber, under, Ui.Ink, _value.Any(TextNormalizer.IsArabicLetter) ? f | TextFormatFlags.RightToLeft : f);
        }
    }
}
