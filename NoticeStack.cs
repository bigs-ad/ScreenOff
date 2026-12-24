using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

internal sealed partial class RoundApp
{
    sealed class NoticeStack : IDisposable
    {
        const double CardWidth = 368, CardHeight = 78, Gap = 12, Step = CardHeight + Gap;
        // The bottom slot belongs to the separate, time-critical "暂不息屏" button.
        const double Bottom = 16 + Step;
        internal sealed class Notice
        {
            public readonly DateTime At;
            public readonly string Message;
            public Border Card;

            public Notice(DateTime at, string message)
            {
                At = at;
                Message = message;
            }
        }

        readonly List<Notice> pending = new List<Notice>();
        readonly Canvas cards = new Canvas { ClipToBounds = true };
        readonly ScrollBar bar = new ScrollBar { Width = 9, MinWidth = 0, SmallChange = 1, Focusable = false };
        Window window;
        int capacity, previousFirst;
        bool arranging, disposed;

        void CreateWindow()
        {
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Right);
            root.Children.Add(bar);
            root.Children.Add(cards);
            window = ScheduledOffToast.Popup("定时提醒", root, CardWidth + bar.Width, Step);
            window.Closing += (s,e) => e.Cancel = !disposed;
            window.PreviewMouseWheel += (s,e) => {
                if (bar.Maximum == 0) return;
                bar.Value = Math.Round(bar.Value) - Math.Sign(e.Delta);
                e.Handled = true;
            };
            bar.ValueChanged += (s,e) => { if (!arranging) Render(false, 0); };
            window.SourceInitialized += delegate {
                var source = (HwndSource)PresentationSource.FromVisual(window);
                source.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) {
                    if (msg == 0x7e || msg == 0x2e0 || (msg == 0x1a && w.ToInt64() == 47)) {
                        // Monitor, DPI or work-area change while reminders are still pending.
                        window.Dispatcher.BeginInvoke(new Action(() => {
                            if (!disposed && window.IsVisible) Place(Forms.Screen.FromHandle(h), 0);
                        }));
                    }
                    return IntPtr.Zero;
                });
            };
        }

        public void Push(ICollection<Notice> batch)
        {
            if (disposed || batch.Count == 0) return;
            pending.AddRange(batch);
            if (window == null) CreateWindow();
            if (!window.IsVisible) window.Show();
            bool full;
            Place(ScheduledOffToast.ForegroundScreen(out full), batch.Count);
        }

        void Place(Forms.Screen screen, int added)
        {
            var source = PresentationSource.FromVisual(window);
            double height = screen.WorkingArea.Height / source.CompositionTarget.TransformToDevice.M22;
            capacity = Math.Max(1, (int)((height - Bottom) / Step));
            window.Height = capacity * Step - Gap;
            ScheduledOffToast.PlacePopup(window, screen, 16 - bar.Width, Bottom);
            Arrange(added);
        }

        void Arrange(int added)
        {
            arranging = true;
            bar.ViewportSize = bar.LargeChange = capacity;
            bar.Maximum = Math.Max(0, pending.Count - capacity);
            bar.Visibility = bar.Maximum == 0 ? Visibility.Hidden : Visibility.Visible;
            if (added > 0) bar.Value = bar.Maximum;
            arranging = false;
            Render(SystemParameters.ClientAreaAnimation, added);
        }

        // Offscreen rows retain their time and message, not live controls.
        void Render(bool animate, int added)
        {
            int first = (int)Math.Round(bar.Value);
            int end = Math.Min(pending.Count, first + capacity);
            // A batch slides in as one group. An older row revealed by a dismissal enters from above.
            int shift = added > 0 ? Math.Min(added, capacity) : first < previousFirst ? -1 : 1;
            previousFirst = first;
            for (int i = 0; i < pending.Count; i++) {
                var item = pending[i];
                if (i < first || i >= end) {
                    if (item.Card != null) { cards.Children.Remove(item.Card); item.Card = null; }
                    continue;
                }
                double target = (capacity - end + i) * Step;
                if (item.Card == null) {
                    item.Card = CreateCard(item);
                    item.Card.RenderTransform = new TranslateTransform(0, target + shift * Step);
                    cards.Children.Add(item.Card);
                    if (animate) item.Card.BeginAnimation(UIElement.OpacityProperty, Fade(0, 1, 180));
                }
                var move = (TranslateTransform)item.Card.RenderTransform;
                double from = move.Y;
                move.Y = target;
                if (!animate || from == target) {
                    move.BeginAnimation(TranslateTransform.YProperty, null);
                    continue;
                }
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(240)) {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
            }
        }

        Border CreateCard(Notice item)
        {
            var body = new StackPanel();
            var row = Row(body, CardHeight - 2, 43, 0, 98);
            var bell = Put(row, 0, Glyph(icons[(int)PlanKind.Notice], 24, "NoticeColor"));
            bell.HorizontalAlignment = HorizontalAlignment.Left;
            var copy = Put(row, 1, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) });
            bool custom = !String.IsNullOrWhiteSpace(item.Message);
            copy.Children.Add(Text(custom ? item.At.ToString("M月d日 · HH:mm:ss") : "定时提醒 · " + item.At.ToString("M月d日"), 13, "Mute"));
            var headline = Text(custom ? item.Message : "已到 " + item.At.ToString("HH:mm:ss"), custom ? 16 : 18);
            headline.FontWeight = FontWeights.SemiBold;
            headline.Margin = new Thickness(0, 2, 0, 0);
            if (custom) {
                headline.TextWrapping = TextWrapping.Wrap;
                headline.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                headline.LineHeight = 21;
                headline.MaxHeight = 2 * headline.LineHeight;
                MessageTip(copy, item.Message);
            }
            copy.Children.Add(headline);
            var ack = Put(row, 2, Btn("知道了", () => Acknowledge(item)));
            ack.Height = 38;
            ack.FontSize = 14;
            ack.Margin = new Thickness(0);
            ack.Focusable = false;
            ack.SetResourceReference(Control.BackgroundProperty, "Active");
            ack.SetResourceReference(Control.ForegroundProperty, "ActiveInk");
            AutomationProperties.SetHelpText(ack, "确认 " + item.At.ToString("MM-dd HH:mm:ss") + " 的提醒" + (custom ? "：" + item.Message : ""));
            var card = Shell(body, 18, "Panel");
            card.Width = CardWidth;
            card.Height = CardHeight;
            card.Padding = new Thickness(18, 0, 16, 0);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            return card;
        }

        static DoubleAnimation Fade(double from, double to, int ms)
        {
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop };
        }

        void Acknowledge(Notice item)
        {
            var card = item.Card;
            if (card == null || !card.IsHitTestVisible) return;
            card.IsHitTestVisible = false;
            Action finish = () => {
                if (disposed || !pending.Remove(item)) return;
                if (item.Card != null) cards.Children.Remove(item.Card);
                if (pending.Count == 0) window.Hide();
                else Arrange(0);
            };
            if (!SystemParameters.ClientAreaAnimation) { finish(); return; }
            var fade = Fade(card.Opacity, 0, 110);
            fade.Completed += delegate { finish(); };
            card.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        public void Dispose()
        {
            disposed = true;
            pending.Clear();
            if (window != null) window.Close();
        }
    }
}
