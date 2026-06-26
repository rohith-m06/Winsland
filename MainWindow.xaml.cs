using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace WinIsland
{
    public enum IslandState
    {
        Collapsed,   // 0: Small pill shape (system idle)
        MediaRecord, // 1: Wider pill shape (Spotify / media player tracking)
        Notification // 2: Large rounded card shape (alerts / system popups)
    }
    public partial class MainWindow : Window
    {
        // --- Win32 Native Constants ---
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        // --- Win32 Native Function Declarations via P/Invoke ---
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public MainWindow()
        {
            InitializeComponent();
            CenterIslandOnDisplay();

            // Attach a background key hook down to our container pipeline
            this.KeyDown += MainWindow_KeyDown;
        }

        private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Press '1' for Standard Pill, '2' for Spotify Wide Mode, '3' for Large Notification Card!
            if (e.Key == System.Windows.Input.Key.D1) TargetIslandState(IslandState.Collapsed);
            if (e.Key == System.Windows.Input.Key.D2) TargetIslandState(IslandState.MediaRecord);
            if (e.Key == System.Windows.Input.Key.D3) TargetIslandState(IslandState.Notification);
        }
        
        // This built-in WPF event triggers the moment the window structure finishes rendering its native OS handle
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // 1. Fetch the low-level Windows HWND (Window Handle) pointer for this application
            IntPtr hwnd = new WindowInteropHelper(this).Handle;

            // 2. Retrieve the existing extended window style bytes from the Windows Kernel
            int extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

            // 3. Apply bitwise OR flags to inject our structural behaviors:
            //    - WS_EX_TRANSPARENT: Tells the OS to ignore mouse clicks on this window frame completely.
            //    - WS_EX_TOOLWINDOW: Completely hides the window from the Alt+Tab switching menu.
            SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
        }

        private void CenterIslandOnDisplay()
        {
            double monitorWidth = SystemParameters.PrimaryScreenWidth;
            this.Top = 0;
            this.Left = (monitorWidth / 2) - (this.Width / 2);
        }
        private IslandState _currentState = IslandState.Collapsed;

        public void TargetIslandState(IslandState newState)
        {
            if (_currentState == newState) return;
            _currentState = newState;

            double targetWidth = 35;
            double targetHeight = 35;

            switch (newState)
            {
                case IslandState.Collapsed:
                    targetWidth = 35;   // 1: Perfect Circle
                    targetHeight = 35;
                    break;

                case IslandState.MediaRecord:
                    targetWidth = 180;  // 2: The classic sleek pill shape
                    targetHeight = 35;
                    break;

                case IslandState.Notification:
                    targetWidth = 420;  // 3: Large card canvas
                    targetHeight = 120; // Expands down and wide simultaneously!
                    break;
            }

            // Fixed: Passing exactly 2 arguments now to match the method signature!
            TriggerMorphAnimation(targetWidth, targetHeight);
        }

        private void TriggerMorphAnimation(double newWidth, double newHeight)
        {
            ExponentialEase ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 };
            TimeSpan duration = TimeSpan.FromMilliseconds(450);

            // 1. Width Timeline (GPU Accelerated)
            DoubleAnimation widthAnim = new DoubleAnimation(IslandCapsule.Width, newWidth, duration) { EasingFunction = ease };

            // 2. Height Timeline (Fires simultaneously)
            DoubleAnimation heightAnim = new DoubleAnimation(IslandCapsule.Height, newHeight, duration) { EasingFunction = ease };

            // Commit both animations to the rendering pipeline
            IslandCapsule.BeginAnimation(Border.WidthProperty, widthAnim);
            IslandCapsule.BeginAnimation(Border.HeightProperty, heightAnim);
        }

    }
}