using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Threading;
using Saraj.Core.Audio;

namespace Saraj.App.Panel;

/// <summary>
/// Live microphone waveform: one rounded bar per 20 ms frame, newest on the right. Mint while you're
/// speaking, dim otherwise, and a flat line when muted. Levels arrive on an audio thread and are drawn
/// at about 30 frames a second.
/// </summary>
internal sealed class WaveformView : FrameworkElement
{
    private const int Bars = 24;
    private const double FloorDb = -65;
    private const double CeilingDb = -18;

    private readonly ConcurrentQueue<VoiceFrame> incoming = new();
    private readonly VoiceFrame[] history = new VoiceFrame[Bars];
    private readonly DispatcherTimer timer;
    private int next;
    private bool muted;

    public WaveformView()
    {
        Array.Fill(history, new VoiceFrame(Pcm.MinLevelDb, false, false));
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Drain(), Dispatcher);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                timer.Start();
            }
            else
            {
                timer.Stop();
            }
        };
    }

    public Brush VoiceBrush { get; set; } = Brushes.MediumAquamarine;

    public Brush QuietBrush { get; set; } = Brushes.Gray;

    public bool Muted
    {
        get => muted;
        set
        {
            muted = value;
            InvalidateVisual();
        }
    }

    /// <summary>Safe from any thread.</summary>
    public void Push(VoiceFrame frame)
    {
        incoming.Enqueue(frame);
        while (incoming.Count > Bars * 2)
        {
            incoming.TryDequeue(out _);
        }
    }

    public void Clear()
    {
        incoming.Clear();
        Array.Fill(history, new VoiceFrame(Pcm.MinLevelDb, false, false));
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(Bars * 3.5, 22);

    /// <summary>Screen readers see it as an image named by AutomationProperties.Name, such as "Microphone level".</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new WaveformPeer(this);

    private sealed class WaveformPeer(WaveformView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(WaveformView);

        protected override string GetItemStatusCore() => ((WaveformView)Owner).Muted ? "Microphone off" : "Listening";
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // whole area is clickable

        var mid = h / 2;
        if (muted)
        {
            dc.DrawRoundedRectangle(QuietBrush, null, new Rect(2, mid - 1, Math.Max(0, w - 4), 2), 1, 1);
            return;
        }

        var slot = w / Bars;
        var barWidth = Math.Max(1.5, slot * 0.55);
        for (var i = 0; i < Bars; i++)
        {
            var frame = history[(next + i) % Bars];
            var t = Math.Clamp((frame.LevelDb - FloorDb) / (CeilingDb - FloorDb), 0, 1);
            var barHeight = Math.Max(2, t * h);
            var x = (i * slot) + ((slot - barWidth) / 2);
            dc.DrawRoundedRectangle(
                frame.Voiced || frame.Speaking ? VoiceBrush : QuietBrush,
                null,
                new Rect(x, mid - (barHeight / 2), barWidth, barHeight),
                barWidth / 2,
                barWidth / 2);
        }
    }

    private void Drain()
    {
        var changed = false;
        while (incoming.TryDequeue(out var frame))
        {
            history[next] = frame;
            next = (next + 1) % Bars;
            changed = true;
        }

        if (changed)
        {
            InvalidateVisual();
        }
    }
}
