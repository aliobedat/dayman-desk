using System.Globalization;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// «تأكيد الحقول» (WO-86 item 1): the first text receipt after pairing, with the detected invoice-number line and
/// total line highlighted. The owner keeps them or taps the right line for each, then confirms.
/// </summary>
sealed class ConfirmFieldsForm : Form
{
    readonly FieldConfirmation _p;
    readonly Func<int, int, string?> _confirm;
    readonly ListBox _lines = new()
    {
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30, Dock = DockStyle.Fill, IntegralHeight = false,
        BorderStyle = BorderStyle.None, Font = Ui.Mono, RightToLeft = RightToLeft.Yes,
    };
    readonly Label _invoiceValue = Ui.Text("", Ui.Strong);
    readonly Label _totalValue = Ui.Text("", Ui.Strong);
    readonly Button _ok = Ui.Primary("تأكيد وحفظ");
    int _invoice, _total;

    public ConfirmFieldsForm(FieldConfirmation p, Func<int, int, string?> confirm)
    {
        _p = p;
        _confirm = confirm;
        _invoice = p.InvoiceLine;
        _total = p.TotalLine;

        Text = "تأكيد الحقول";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = Ui.Body;
        BackColor = Ui.Canvas;
        ClientSize = new Size(720, 700);
        MinimumSize = new Size(600, 520);
        StartPosition = FormStartPosition.CenterParent;
        // WO-135: on a small screen the whole window, buttons included, stays on it.
        Load += (_, _) =>
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (Width <= wa.Width && Height <= wa.Height) return;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, wa.Width), Math.Min(MinimumSize.Height, wa.Height));
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
        };
        MinimizeBox = false;
        ShowInTaskbar = false;
        Icon = AppIcon.Value;

        var intro = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(20, 16, 20, 8), BackColor = Ui.Canvas };
        var heading = Ui.Text("هذه أول فاتورة بعد ربط الجهاز.", Ui.Heading);
        heading.Margin = new Padding(6, Ui.Px(12), 4, 4);
        var headRow = Ui.Row(new IconTile(Glyph.Receipt, Ui.Accent, Ui.AccentSoft), heading);
        headRow.WrapContents = false;
        intro.Controls.Add(headRow);
        intro.Controls.Add(Ui.Text("تأكد أن البرنامج اختار السطر الصحيح لرقم الفاتورة وللمجموع النهائي (المبلغ الذي دفعه الزبون). " +
            "إن كان أحدهما خطأ فاضغط على السطر الصحيح ثم على الزر المناسب. يحفظ البرنامج اختيارك ويستخدمه في كل الفواتير التالية.",
            Ui.Body, Ui.Ink, 680));

        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 4, 20, 4), BackColor = Ui.Canvas };
        var border = new Card("", 0) { Dock = DockStyle.Fill, AutoSize = false, MinimumSize = Size.Empty, MaximumSize = Size.Empty, Padding = new Padding(12, 10, 12, 12) };
        border.Controls.Clear();
        border.Controls.Add(_lines);
        listHost.Controls.Add(border);
        foreach (var l in p.Lines) _lines.Items.Add(l);
        _lines.DrawItem += DrawLine;

        var setInvoice = Ui.Secondary("هذا سطر رقم الفاتورة");
        // WO-91: the same rule as «تأكيد وحفظ» (DeskAgent.ConfirmFields), so a line the window accepts is never refused.
        setInvoice.Click += (_, _) => Choose(ref _invoice, ReceiptExtractor.InvoiceLineProblem);
        var setTotal = Ui.Secondary("هذا سطر المجموع");
        setTotal.Click += (_, _) => Choose(ref _total, ReceiptExtractor.TotalLineProblem);

        var values = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Ui.Surface };
        values.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        values.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        values.Controls.Add(Ui.Text("رقم الفاتورة", Ui.Body, Ui.Muted));
        values.Controls.Add(_invoiceValue);
        values.Controls.Add(Ui.Text("المجموع", Ui.Body, Ui.Muted));
        values.Controls.Add(_totalValue);

        var later = Ui.Secondary("لاحقاً");
        // WO-124: the receipt as the program decoded it, so an installer can photograph what it really reads.
        var picture = Ui.Secondary("صورة الفاتورة");
        picture.Visible = p.Picture != null;
        picture.Click += (_, _) => ShowPicture(p.Picture!);
        later.DialogResult = DialogResult.Cancel;
        _ok.Click += (_, _) => Confirm();

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(20, 8, 20, 16), BackColor = Ui.Canvas };
        bottom.Controls.Add(Ui.Row(setInvoice, setTotal));
        var valuesCard = new Card("", 420);
        valuesCard.Body.Controls.Clear();
        valuesCard.Padding = new Padding(18, 10, 18, 10);
        valuesCard.Margin = new Padding(4, 6, 4, 8);
        valuesCard.Add(values);
        bottom.Controls.Add(valuesCard);
        bottom.Controls.Add(Ui.Text("لا تُسجَّل الفواتير ولا يُطبع QR حتى تضغط «تأكيد وحفظ».", Ui.Body, Ui.Muted, 680));
        bottom.Controls.Add(Ui.Row(_ok, later, picture));

        Controls.Add(listHost);
        Controls.Add(bottom);
        Controls.Add(intro);
        CancelButton = later;

        if (_invoice >= 0) _lines.SelectedIndex = _invoice;
        UpdateValues();
        Ui.LatinDigits(this);
    }

    void Choose(ref int field, Func<IReadOnlyList<string>, int, string?> problem)
    {
        int i = _lines.SelectedIndex;
        if (i < 0 || i >= _p.Lines.Count)
        {
            Msg("اضغط أولاً على السطر الصحيح في الفاتورة.", MessageBoxIcon.Information);
            return;
        }
        if (problem(_p.Lines, i) is { } reason)
        {
            Msg(reason, MessageBoxIcon.Warning);
            return;
        }
        field = i;
        _lines.Invalidate();
        UpdateValues();
    }

    void UpdateValues()
    {
        // Exactly the values «تأكيد وحفظ» learns: a line it cannot learn shows no value here.
        string? inv = ReceiptExtractor.LearnInvoice(_p.Lines, _invoice, _invoice == _p.InvoiceLine ? _p.InvoiceNo : null)?.value;
        decimal? tot = ReceiptExtractor.LearnTotal(_p.Lines, _total)?.value;
        _invoiceValue.Text = inv ?? "لم يُحدَّد. اضغط على سطر رقم الفاتورة ثم «هذا سطر رقم الفاتورة».";
        _invoiceValue.ForeColor = inv != null ? Ui.Ink : Ui.Danger;
        _totalValue.Text = tot != null ? tot.Value.ToString("0.000", CultureInfo.InvariantCulture) + " دينار" : "لم يُحدَّد. اضغط على سطر المجموع ثم «هذا سطر المجموع».";
        _totalValue.ForeColor = tot != null ? Ui.Ink : Ui.Danger;
        _ok.Enabled = inv != null && tot != null && _invoice != _total;
    }

    void Confirm()
    {
        var error = _confirm(_invoice, _total);
        if (error != null) { Msg(error, MessageBoxIcon.Warning); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    void DrawLine(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _p.Lines.Count) return;
        bool inv = e.Index == _invoice, tot = e.Index == _total, sel = (e.State & DrawItemState.Selected) != 0;
        Color back = inv ? Ui.WarningBg : tot ? Ui.SuccessBg : Ui.Surface;
        using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
        if (sel)
        {
            using var pen = new Pen(Ui.Accent, 2);
            e.Graphics.DrawRectangle(pen, e.Bounds.X + 1, e.Bounds.Y + 1, e.Bounds.Width - 3, e.Bounds.Height - 3);
        }
        var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
        string? tag = inv ? "رقم الفاتورة" : tot ? "المجموع" : null;
        const TextFormatFlags rtl = TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        int tagWidth = 0;
        if (tag != null)
        {
            // The tag (text, not colour alone) on the left edge; the receipt line keeps the rest.
            tagWidth = TextRenderer.MeasureText(tag, Ui.Strong).Width + 16;
            var tagRect = new Rectangle(rect.X, rect.Y, tagWidth, rect.Height);
            TextRenderer.DrawText(e.Graphics, tag, Ui.Strong, tagRect, inv ? Ui.Warning : Ui.Success, rtl | TextFormatFlags.Left);
        }
        var lineRect = new Rectangle(rect.X + tagWidth, rect.Y, rect.Width - tagWidth, rect.Height);
        TextRenderer.DrawText(e.Graphics, Ui.Latin(_p.Lines[e.Index]), Ui.Mono, lineRect, Ui.Ink, rtl | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
    }

    void Msg(string text, MessageBoxIcon icon) => Ui.Msg(this, text, "تأكيد الحقول", icon);

    /// <summary>WO-124: the decoded receipt picture in a scrollable window (black dots on white, 1:1).</summary>
    static void ShowPicture(MonoBitmap m)
    {
        var bmp = new System.Drawing.Bitmap(m.Width, m.Height);
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                bmp.SetPixel(x, y, m.Pixels[y * m.Width + x] != 0 ? System.Drawing.Color.Black : System.Drawing.Color.White);
        var form = new Form
        {
            Text = "صورة الفاتورة كما قرأها البرنامج",
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            AutoScroll = true,
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new System.Drawing.Size(Math.Min(m.Width + 40, 900), Math.Min(m.Height + 20, 700)),
            BackColor = System.Drawing.Color.White,
        };
        form.Controls.Add(new PictureBox { Image = bmp, SizeMode = PictureBoxSizeMode.AutoSize, Location = new System.Drawing.Point(10, 10) });
        form.FormClosed += (_, _) => bmp.Dispose();
        form.Show();
    }
}
