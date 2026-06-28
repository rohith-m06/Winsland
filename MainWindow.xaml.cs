using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Winsland
{
    // Pure Application Level Priority Structure
    public enum AppPriority
    {
        None = 0,        // System Idle / Hidden
        PassiveStatus = 1, // Battery / Hardware updates 
        ActiveMedia = 2    // Messaging / Spotify streams (High Pull Down Priority)
    }

    public enum IslandState
    {
        Hidden,
        DropletHint,
        ActivePill
    }

    public partial class MainWindow : Window
    {
        private PowerMonitor _powerMonitor;
        private TextBlock? _islandStatusText;
        private IslandState _currentState = IslandState.Hidden;
        private AppPriority _activeAppPriority = AppPriority.None;

        // Timers for tracking the interaction cycles without utilizing loops
        private DispatcherTimer _hoverDwellTimer;
        private DispatcherTimer _screenVisibilityCountdown;
        private DispatcherTimer _mouseCeilingPoller;

        // Win32 Hooks
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        public MainWindow()
        {
            InitializeComponent();
            _islandStatusText = FindName("IslandStatusText") as TextBlock;
            CenterIslandOnDisplay();
            SetupTimerArchitectures();

            // UPDATED: Now receiving our rich data packet from your friend's backend engine
            _powerMonitor = new PowerMonitor((packet) =>
            {
                _activeAppPriority = AppPriority.PassiveStatus;

                // 1. Evaluate the hardware layout packet and string configurations
                if (packet.IsCharging)
                {
                    _islandStatusText!.Text = $"⚡ Charging {packet.BatteryPercentage}%";
                    _islandStatusText!.Visibility = Visibility.Visible;
                    TriggerIslandEngagement(140, 35, 3000); // Widens smoothly to hold text for 3 seconds
                }
                else
                {
                    _islandStatusText!.Text = $"🔋 Battery {packet.BatteryPercentage}%";
                    _islandStatusText!.Visibility = Visibility.Visible;
                    TriggerIslandEngagement(140, 35, 3000); // Shows discharge trace status for 3 seconds
                }
            });

            this.Loaded += (s, e) => {
                this.Focus();
                _mouseCeilingPoller.Start();
                _powerMonitor.VerifyCurrentPowerState();
            };
        }

        private void SetupTimerArchitectures()
        {
            // 1. Mouse ceiling detector polling interval (fires lightly to check cursor position)
            _mouseCeilingPoller = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _mouseCeilingPoller.Tick += PollMouseCeilingIntersects;

            // 2. Dwell filter buffer (150ms hover check to verify user intent)
            _hoverDwellTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _hoverDwellTimer.Tick += (s, e) => {
                _hoverDwellTimer.Stop();
                _activeAppPriority = AppPriority.ActiveMedia;
                TriggerIslandEngagement(220, 35, 4000); // Expand to dynamic interactive pill for 4 seconds
            };

            // 3. Screen visibility lifespans countdown clock (DUPLICATE REMOVED CLEANLY)
            _screenVisibilityCountdown = new DispatcherTimer();
            _screenVisibilityCountdown.Tick += (s, e) => {
                _screenVisibilityCountdown.Stop();

                _islandStatusText!.Visibility = Visibility.Collapsed; // Hide the text line before retracting!

                AnimateIslandTransform(-45, 35, 35);
                _currentState = IslandState.Hidden;
                _activeAppPriority = AppPriority.None;
            };
        }

        private void PollMouseCeilingIntersects(object sender, EventArgs e)
        {
            if (GetCursorPos(out POINT pt))
            {
                double screenWidth = SystemParameters.PrimaryScreenWidth;
                double middleZoneLeft = (screenWidth / 2) - 150;
                double middleZoneRight = (screenWidth / 2) + 150;

                // Check if cursor hits the top 4 pixels explicitly inside the Middle Bezel Zone
                if (pt.Y <= 4 && pt.X >= middleZoneLeft && pt.X <= middleZoneRight)
                {
                    if (_currentState == IslandState.Hidden)
                    {
                        _currentState = IslandState.DropletHint;
                        AnimateIslandTransform(-35, 45, 35); // Peek down a tiny droplet sliver hint
                        _hoverDwellTimer.Start();
                    }
                }
                else
                {
                    // If cursor breaks away before the 150ms threshold passes, retract immediately
                    if (_currentState == IslandState.DropletHint)
                    {
                        _hoverDwellTimer.Stop();
                        AnimateIslandTransform(-45, 35, 35);
                        _currentState = IslandState.Hidden;
                    }
                }
            }
        }

        public void TriggerIslandEngagement(double targetWidth, double targetHeight, int activeLifespanMs)
        {
            _currentState = IslandState.ActivePill;

            // Drop down smoothly onto the screen canvas (Y = 0) while sizing dimensions
            AnimateIslandTransform(0, targetWidth, targetHeight);

            // Arm the countdown clock to manage automatic rollback
            _screenVisibilityCountdown.Stop();
            _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(activeLifespanMs);
            _screenVisibilityCountdown.Start();
        }

        private void AnimateIslandTransform(double targetY, double targetWidth, double targetHeight)
        {
            // Bumping the exponent down to 4 makes the initial drop less aggressive
            ExponentialEase ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };

            // Changing this from 400ms to 750ms slows down the physical drop cycle beautifully
            TimeSpan duration = TimeSpan.FromMilliseconds(750);

            DoubleAnimation yAnim = new DoubleAnimation(CapsuleTranslation.Y, targetY, duration) { EasingFunction = ease };
            DoubleAnimation wAnim = new DoubleAnimation(IslandCapsule.Width, targetWidth, duration) { EasingFunction = ease };
            DoubleAnimation hAnim = new DoubleAnimation(IslandCapsule.Height, targetHeight, duration) { EasingFunction = ease };

            CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, yAnim);
            IslandCapsule.BeginAnimation(Border.WidthProperty, wAnim);
            IslandCapsule.BeginAnimation(Border.HeightProperty, hAnim);
        }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
        }

        private void CenterIslandOnDisplay()
        {
            this.Top = 0;
            this.Left = (SystemParameters.PrimaryScreenWidth / 2) - (this.Width / 2);
        }
    }
}