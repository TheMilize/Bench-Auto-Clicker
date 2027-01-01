using System.Drawing.Drawing2D;

namespace BenchAutoClicker;

internal sealed record TrayMacro(string Name, string Hotkey, bool Enabled);

/// <summary>What the tray can do with macros. The list comes from the disk, so it is read when a menu opens.</summary>
/// <param name="SetEnabled">Returns false when the macro stays as it was, for example because its shortcut is taken.</param>
internal sealed record TrayMacros(Func<IReadOnlyList<TrayMacro>> List, Action<string> Start, Func<string, bool, bool> SetEnabled)
{
    public static TrayMacros None { get; } = new(() => [], _ => { }, (_, _) => false);
}

/// <summary>The macros of the tray window: a click on a name starts the macro, the switch on the right turns it on or off.</summary>
internal sealed class TrayMacroList : RowListBox
{
    public const int LogicalRowHeight = 34;
    private const int SwitchArea = 48;
    private readonly ToolTip _toolTip = new();
    private IReadOnlyList<TrayMacro> _macros = [];
    private string? _current;
    private bool _busy;
    private (int Row, bool Switch) _hovered = (-1, false);
    private (int Row, bool Switch) _pressed = (-1, false);
    private long _ignoreMouseUntil;

    public TrayMacroList() : base(LogicalRowHeight)
    {
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);
    }

    /// <summary>A click on the name: start this macro, or stop it while it runs.</summary>
    public event Action<TrayMacro>? NameClicked;
    public event Action<TrayMacro>? SwitchClicked;

    public void ShowMacros(IReadOnlyList<TrayMacro> macros)
    {
        // The text is not drawn: it is what a screen reader says.
        var spoken = macros.Select(macro => (object)(macro.Enabled ? macro.Name : macro.Name + ", " + AppStrings.T("отключён", "off"))).ToArray();
        if (_macros.SequenceEqual(macros) && Items.Cast<object>().SequenceEqual(spoken)) return;
        _macros = macros;
        var (top, selected) = (TopIndex, SelectedIndex);
        BeginUpdate();
        Items.Clear();
        Items.AddRange(spoken);
        if (selected < macros.Count) SelectedIndex = selected;
        if (top < macros.Count) TopIndex = top;
        EndUpdate();
    }

    /// <param name="current">The macro that runs, or the one that the start button would run.</param>
    public void ShowState(string? current, bool busy)
    {
        if (_current == current && _busy == busy) return;
        (_current, _busy) = (current, busy);
        Invalidate();
    }

    public void ShowCurrent()
    {
        for (var row = 0; row < _macros.Count; row++)
        {
            if (!IsCurrent(_macros[row])) continue;
            SelectedIndex = row; // Scrolls to it and is where the arrow keys begin.
            return;
        }
    }

    /// <summary>The rows appeared under the pointer: a double click meant for something else must not start a macro.</summary>
    public void IgnoreDoubleClick() => _ignoreMouseUntil = Environment.TickCount64 + SystemInformation.DoubleClickTime;

    public void RefreshAppearance()
    {
        AccessibleName = AppStrings.T("Макросы", "Macros");
        if (IsHandleCreated) Theme.ApplyScrollBars(this);
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshAppearance();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private bool IsCurrent(TrayMacro macro) => string.Equals(macro.Name, _current, StringComparison.OrdinalIgnoreCase);

    private bool CanClick((int Row, bool Switch) place) =>
        place.Row >= 0 && place.Row < _macros.Count &&
        (_busy ? !place.Switch && IsCurrent(_macros[place.Row]) : place.Switch || _macros[place.Row].Enabled);

    private void Act((int Row, bool Switch) place)
    {
        if (!CanClick(place)) return;
        var macro = _macros[place.Row];
        if (place.Switch) SwitchClicked?.Invoke(macro);
        else NameClicked?.Invoke(macro);
    }

    private (int Row, bool Switch) PlaceAt(Point point)
    {
        var row = IndexFromPoint(point);
        return row < 0 ? (-1, false) : (row, point.X >= GetItemRectangle(row).Right - LogicalToDeviceUnits(SwitchArea));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Hover(PlaceAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover((-1, false));
    }

    private void Hover((int Row, bool Switch) place)
    {
        if (place == _hovered) return;
        var previous = _hovered.Row;
        _hovered = place;
        foreach (var row in new[] { previous, place.Row }.Distinct())
            if (row >= 0 && row < Items.Count) Invalidate(GetItemRectangle(row));
        Cursor = CanClick(place) ? Cursors.Hand : Cursors.Default;
        _toolTip.SetToolTip(this, !CanClick(place) ? string.Empty
            : place.Switch
                ? _macros[place.Row].Enabled
                    ? AppStrings.Format("Отключить «{0}»", "Turn off “{0}”", _macros[place.Row].Name)
                    : AppStrings.Format("Включить «{0}»", "Turn on “{0}”", _macros[place.Row].Name)
                : _busy
                    ? AppStrings.Format("Остановить «{0}»", "Stop “{0}”", _macros[place.Row].Name)
                    : AppStrings.Format("Запустить «{0}»", "Start “{0}”", _macros[place.Row].Name));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _pressed = e.Button == MouseButtons.Left && Environment.TickCount64 >= _ignoreMouseUntil ? PlaceAt(e.Location) : (-1, false);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var pressed = _pressed;
        _pressed = (-1, false);
        if (e.Button == MouseButtons.Left && pressed == PlaceAt(e.Location)) Act(pressed);
    }

    // Otherwise Enter would press the start button of the window.
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyData is not (Keys.Enter or Keys.Space)) return;
        e.Handled = true;
        e.SuppressKeyPress = true;
        Act((SelectedIndex, e.KeyData == Keys.Space));
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _macros.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
        // Drawn aside and shown at once: the native list would flicker under the pointer.
        using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds);
        DrawRow(buffer.Graphics, e.Bounds, e.Index, focused: Focused && ShowFocusCues && (e.State & DrawItemState.Selected) != 0);
        buffer.Render();
    }

    private void DrawRow(Graphics graphics, Rectangle bounds, int row, bool focused)
    {
        var macro = _macros[row];
        var current = IsCurrent(macro);
        var overName = _hovered == (row, false) && CanClick(_hovered);
        graphics.Clear(BackColor);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (overName || focused)
        {
            using var path = CardPanel.RoundedRectangle(Rectangle.Inflate(bounds, -1, -1), LogicalToDeviceUnits(7));
            using var fill = new SolidBrush(Theme.CardHover);
            graphics.FillPath(fill, path);
            if (focused)
            {
                using var outline = new Pen(Theme.Accent);
                graphics.DrawPath(outline, path);
            }
        }

        var active = _busy ? current : macro.Enabled;
        var icon = LogicalToDeviceUnits(9);
        var left = bounds.Left + LogicalToDeviceUnits(11);
        var middle = bounds.Top + bounds.Height / 2;
        using (var brush = new SolidBrush(!active ? Theme.Border : _busy ? Theme.Red : current || overName ? Theme.AccentText : Theme.Muted))
        {
            if (_busy && current) graphics.FillRectangle(brush, left, middle - icon / 2, icon, icon);
            else graphics.FillPolygon(brush, new Point[] { new(left, middle - icon / 2), new(left + icon, middle), new(left, middle + icon / 2) });
        }

        var track = new Rectangle(0, 0, LogicalToDeviceUnits(32), LogicalToDeviceUnits(18));
        track.Location = new Point(bounds.Right - LogicalToDeviceUnits(8) - track.Width, middle - track.Height / 2);
        ToggleSwitch.DrawTrack(this, graphics, track, macro.Enabled, macro.Enabled ? 1 : 0, !_busy, hovered: _hovered == (row, true));

        // Without the last flag text ignores that the buffer begins at this row.
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform;
        var right = bounds.Right - LogicalToDeviceUnits(SwitchArea);
        if (macro.Hotkey.Length > 0)
        {
            using var small = Theme.DrawingFont(this, "Segoe UI", 8F);
            var width = TextRenderer.MeasureText(graphics, macro.Hotkey, small, Size.Empty, flags).Width;
            TextRenderer.DrawText(graphics, macro.Hotkey, small, new Rectangle(right - width, bounds.Top, width, bounds.Height),
                macro.Enabled ? Theme.Muted : Theme.Subtle, flags);
            right -= width + LogicalToDeviceUnits(8);
        }
        left += icon + LogicalToDeviceUnits(10);
        using var bold = current ? new Font(Font, FontStyle.Bold) : null;
        TextRenderer.DrawText(graphics, macro.Name, bold ?? Font, Rectangle.FromLTRB(left, bounds.Top, Math.Max(left + 1, right), bounds.Bottom),
            !active ? Theme.Muted : current ? Theme.AccentText : Theme.Text, flags | TextFormatFlags.EndEllipsis);
    }
}
