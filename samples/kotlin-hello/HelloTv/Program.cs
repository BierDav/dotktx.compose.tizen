using System.Runtime.InteropServices;
using hello;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Timer = Tizen.NUI.Timer;

namespace HelloTv;

/// <summary>NUI host for the Kotlin composition: each Kotlin Label is a TextLabel in one column.</summary>
sealed class NuiLabelHost : LabelHost
{
    private readonly View column;
    public NuiLabelHost(View column) => this.column = column;

    public object createLabel() => new TextLabel
    {
        TextColor = Color.White,
        PointSize = 28,
        WidthResizePolicy = ResizePolicyType.FillToParent,
        HeightResizePolicy = ResizePolicyType.FitToChildren,
    };

    public void setText(object label, string text) => ((TextLabel)label).Text = text;

    public void insert(int index, object label)
    {
        // View.Add only appends: take the tail off, append the new label, put the tail back.
        var tail = column.Children.Skip(index).ToList();
        foreach (var c in tail) column.Remove(c);
        column.Add((View)label);
        foreach (var c in tail) column.Add(c);
    }

    public void remove(int index, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var child = column.Children[index];
            column.Remove(child);
            child.Dispose();
        }
    }

    public void move(int from, int to, int count)
    {
        var dest = from > to ? to : to - count;
        var moved = column.Children.Skip(from).Take(count).ToList();
        foreach (var v in moved) column.Remove(v);
        for (var i = 0; i < moved.Count; i++) insert(dest + i, moved[i]);
    }

    public void clear()
    {
        foreach (var child in column.Children.ToList()) { column.Remove(child); child.Dispose(); }
    }

}

sealed class App : NUIApplication
{
    private HelloCounter? counter;
    private Timer? timer;

    protected override void OnCreate()
    {
        base.OnCreate();
        var window = Window.Instance;
        window.BackgroundColor = new Color(0.08f, 0.08f, 0.12f, 1f);
        var column = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            Padding = new Extents(96, 96, 96, 96),
            Layout = new LinearLayout { LinearOrientation = LinearLayout.Orientation.Vertical, CellPadding = new Size2D(0, 24) },
        };
        window.Add(column);

        var runtime = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}";
        counter = new HelloCounter(new NuiLabelHost(column), runtime);
        counter.start();

        window.KeyEvent += (_, e) =>
        {
            if (e.Key.State != Key.StateType.Down) return;
            if (e.Key.KeyPressedName is "XF86Back" or "Escape") { Exit(); return; }
            counter.onKey(e.Key.KeyPressedName);
        };
        timer = new Timer(16);
        timer.Tick += (_, _) => { counter.pump(); return true; };
        timer.Start();
    }

    protected override void OnTerminate()
    {
        timer?.Stop();
        counter?.dispose();
        base.OnTerminate();
    }

    static void Main(string[] args) => new App().Run(args);
}
