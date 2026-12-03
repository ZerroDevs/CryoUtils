using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CryoUtils.Services;

namespace CryoUtils.Views
{
    public partial class RecordingHudWindow : Window
    {
        private static readonly SolidColorBrush RecordDotBrush = CreateFrozenBrush(Color.FromRgb(239, 68, 68));
        private static readonly SolidColorBrush ReplayDotBrush = CreateFrozenBrush(Color.FromRgb(56, 189, 248));

        public RecordingHudWindow()
        {
            InitializeComponent();
            Loaded += (_, _) => PositionCorner();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(
                hwnd,
                NativeMethods.GWL_EXSTYLE,
                new IntPtr(
                    exStyle |
                    NativeMethods.WS_EX_NOACTIVATE |
                    NativeMethods.WS_EX_TOOLWINDOW |
                    NativeMethods.WS_EX_TRANSPARENT |
                    NativeMethods.WS_EX_TOPMOST));

            // Exclude the HUD badge from WGC captures so it never appears inside recordings.
            try
            {
                NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            }
            catch
            {
            }
        }

        public void UpdateBadge(string text, bool isRecording)
        {
            TxtStatus.Text = text;
            DotIndicator.Fill = isRecording ? RecordDotBrush : ReplayDotBrush;
            if (IsLoaded)
            {
                PositionCorner();
            }
        }

        private void PositionCorner()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Math.Max(ActualWidth, 88) - 16;
            Top = area.Top + 14;
        }

        private static SolidColorBrush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
