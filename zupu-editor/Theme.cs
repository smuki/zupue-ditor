using System.Drawing;
using System.Windows.Forms;

namespace ZupuEditor;

/// <summary>统一外观：字体、颜色、按钮与输入控件工厂。整体沿用原软件的灰色工具栏 + 白色世系树，但字体清晰可读。</summary>
public static class Theme
{
    public const string UiFontName = "Microsoft YaHei UI";
    public const string UiFontFallback = "Segoe UI";

    public static readonly Color FormBack = Color.FromArgb(240, 240, 240);
    public static readonly Color PanelBack = Color.FromArgb(247, 247, 247);
    public static readonly Color HeaderBack = Color.FromArgb(236, 238, 241);
    public static readonly Color BrandColor = Color.FromArgb(120, 44, 34);
    public static readonly Color Accent = Color.FromArgb(33, 99, 160);
    public static readonly Color TextColor = Color.FromArgb(30, 30, 30);
    public static readonly Color MutedText = Color.FromArgb(105, 110, 118);
    public static readonly Color FieldBack = Color.White;
    public static readonly Color ReadOnlyBack = Color.FromArgb(242, 242, 242);
    public static readonly Color TreeBack = Color.White;

    private static readonly string Family = ResolveFamily();

    private static string ResolveFamily()
    {
        try
        {
            using var f = new FontFamily(UiFontName);
            return UiFontName;
        }
        catch
        {
            try { using var f = new FontFamily(UiFontFallback); return UiFontFallback; }
            catch { return SystemFonts.MessageBoxFont!.FontFamily.Name; }
        }
    }

    public static Font Ui(float size = 9.5f, FontStyle style = FontStyle.Regular) => new(Family, size, style, GraphicsUnit.Point);
    public static Font Mono(float size = 9.5f, FontStyle style = FontStyle.Regular) => new("Consolas", size, style, GraphicsUnit.Point);

    /// <summary>创建与窗体风格一致的标准输入框。</summary>
    public static TextBox TextBox(int x, int y, int w, int h = 24, bool readOnly = false, bool multiline = false)
    {
        var t = new TextBox
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Ui(),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = readOnly ? ReadOnlyBack : FieldBack,
            ForeColor = TextColor,
            ReadOnly = readOnly,
            Multiline = multiline,
            AutoSize = false,
            MaxLength = multiline ? 0 : 4000,
            TabStop = !readOnly
        };
        if (multiline)
        {
            t.ScrollBars = ScrollBars.Vertical;
            t.AcceptsReturn = true;
        }
        return t;
    }

    public static ComboBox Combo(int x, int y, int w, bool editable = true, int h = 24)
    {
        var c = new ComboBox
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Ui(),
            DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Standard,
            BackColor = FieldBack,
            ForeColor = TextColor,
            IntegralHeight = false,
            MaxDropDownItems = 16,
            DropDownHeight = 260,
            AutoCompleteMode = AutoCompleteMode.None
        };
        return c;
    }

    /// <summary>原软件风格的工具条按钮：灰底、轻微立体边框。</summary>
    public static Button ToolButton(string text, int x, int y, int w, int h, EventHandler onClick = null, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Ui(9f),
            FlatStyle = FlatStyle.Standard,
            BackColor = primary ? Color.FromArgb(224, 234, 246) : Color.FromArgb(240, 240, 240),
            ForeColor = TextColor,
            UseVisualStyleBackColor = false,
            TabStop = false,
            Cursor = Cursors.Hand
        };
        if (onClick != null) b.Click += onClick;
        return b;
    }

    public static Button DialogButton(string text, int x, int y, int w, int h, EventHandler onClick = null, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Ui(9.5f),
            FlatStyle = FlatStyle.Standard,
            BackColor = primary ? Accent : Color.FromArgb(240, 240, 240),
            ForeColor = primary ? Color.White : TextColor,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand
        };
        if (onClick != null) b.Click += onClick;
        return b;
    }

    public static Label Label(string text, int x, int y, int w = 0, int h = 22, Font font = null, Color? fore = null, ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var l = new Label
        {
            Text = text,
            Location = new Point(x, y),
            AutoSize = w <= 0,
            Font = font ?? Ui(),
            ForeColor = fore ?? TextColor,
            BackColor = Color.Transparent,
            TextAlign = align,
            UseMnemonic = false
        };
        if (w > 0) { l.AutoSize = false; l.Size = new Size(w, h); }
        return l;
    }

    public static void StyleForm(Form f, Color? back = null)
    {
        f.Font = Ui();
        f.BackColor = back ?? FormBack;
        f.ForeColor = TextColor;
        // 沿用原软件的 DPI 不感知方式：由 Windows 统一缩放，布局在不同缩放比例下保持一致。
        f.AutoScaleMode = AutoScaleMode.None;
        f.StartPosition = FormStartPosition.CenterScreen;
        try { f.Icon = AppIcon.Value; } catch { }
    }

    private static readonly Lazy<Icon> AppIcon = new(() =>
    {
        try
        {
            var asm = typeof(Theme).Assembly;
            using var s = asm.GetManifestResourceStream("ZupuEditor.assets.zupu.ico");
            if (s != null) return new Icon(s);
        }
        catch { }
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var ic = Icon.ExtractAssociatedIcon(path);
                if (ic != null) return ic;
            }
        }
        catch { }
        return SystemIcons.Application;
    });
}
