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
    public enum AppPriority { None = 0, PassiveStatus = 1, ActiveMedia = 2 }
    public enum IslandState { Hidden, CeilingPeekMenu, ActivePill }

    public partial class MainWindow : Window
    {
        private PowerMonitor _powerMonitor;
        private MediaMonitor _mediaMonitor;

        private IslandState _currentState = IslandState.Hidden;
        private string _lastActiveAppId = "";
        private string _lastTrackTitle = "";
        private string _targetedSegment = "";

        private bool _isMediaActive = false;
        private bool _isPowerActive = true;

        private POINT _lastMousePoint;
        private int _mouseStillTicks = 0;

        private DispatcherTimer _mouseCeilingPoller;
        private DispatcherTimer _selectionDwellTimer;
        private DispatcherTimer _screenVisibilityCountdown;
        private DispatcherTimer _timelinePoller;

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
        public struct POINT
        {
            public int X; public int Y;
            public override bool Equals(object obj) => obj is POINT p && p.X == X && p.Y == Y;
            public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode();
        }

        public MainWindow()
        {
            InitializeComponent();
            CenterIslandOnDisplay();
            SetupTimerArchitectures();

            MediaView.LinkMediaMonitor(_mediaMonitor = new MediaMonitor((packet) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var session = _mediaMonitor?.CurrentSession;
                    string currentAppId = session?.SourceAppUserModelId ?? "";
                    _isMediaActive = packet.IsPlaying;

                    if (packet.IsPlaying)
                    {
                        BatteryView.Visibility = Visibility.Collapsed;
                        MediaView.Visibility = Visibility.Visible;
                        MediaView.UpdateMediaDetails(packet.Title, packet.Artist, packet.IsPlaying);

                        SetIslandClickable(true);
                        _timelinePoller.Start();

                        if (currentAppId != _lastActiveAppId || packet.Title != _lastTrackTitle)
                        {
                            _lastActiveAppId = currentAppId;
                            _lastTrackTitle = packet.Title;
                            TriggerIslandEngagement(double.NaN, double.NaN, 5000);
                        }
                    }
                }));
            }));

            _powerMonitor = new PowerMonitor((packet) =>
            {
                _isPowerActive = true;
                SetIslandClickable(false);
                _timelinePoller.Stop();

                MediaView.Visibility = Visibility.Collapsed;
                BatteryView.Visibility = Visibility.Visible;
                BatteryView.UpdatePowerDisplay(packet.IsCharging, packet.BatteryPercentage);

                TriggerIslandEngagement(double.NaN, double.NaN, 3000);
            });

            this.Loaded += (s, e) => { _mouseCeilingPoller.Start(); _powerMonitor.VerifyCurrentPowerState(); };
        }

        private void SetupTimerArchitectures()
        {
            _mouseCeilingPoller = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _mouseCeilingPoller.Tick += PollMouseCeilingIntersects;

            _selectionDwellTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _selectionDwellTimer.Tick += (s, e) => { _selectionDwellTimer.Stop(); ExecuteSegmentSelection(); };

            _screenVisibilityCountdown = new DispatcherTimer();
            _screenVisibilityCountdown.Tick += (s, e) => {
                if (MediaView.IsUserDraggingSlider) return;
                _screenVisibilityCountdown.Stop();
                _timelinePoller.Stop();
                BatteryView.Visibility = Visibility.Collapsed;
                MediaView.Visibility = Visibility.Collapsed;
                SetIslandClickable(false);
                AnimateIslandTransform(-45, 35, 35);
                _currentState = IslandState.Hidden;
            };

            _timelinePoller = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timelinePoller.Tick += (s, e) => {
                if (MediaView.IsUserDraggingSlider) return;
                try
                {
                    var session = _mediaMonitor?.CurrentSession;
                    if (session != null)
                    {
                        var timeline = session.GetTimelineProperties();
                        if (timeline != null && timeline.EndTime.TotalSeconds > 0)
                        {
                            TimeSpan passed = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                            var pb = session.GetPlaybackInfo();
                            bool isPlaying = pb != null && pb.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                            TimeSpan livePos = timeline.Position;
                            if (isPlaying) livePos += passed;

                            if (livePos > timeline.EndTime) livePos = timeline.EndTime;
                            if (livePos < TimeSpan.Zero) livePos = TimeSpan.Zero;

                            double pct = (livePos.TotalSeconds / timeline.EndTime.TotalSeconds) * 100;
                            MediaView.UpdateTimelineUI(livePos, timeline.EndTime, pct);
                        }
                    }
                }
                catch { }
            };
        }

        private void PollMouseCeilingIntersects(object sender, EventArgs e)
        {
            if (GetCursorPos(out POINT pt))
            {
                var presentationSource = PresentationSource.FromVisual(this);
                if (presentationSource != null)
                {
                    Matrix transformToDevice = presentationSource.CompositionTarget.TransformToDevice;

                    double windowLeftPhysical = this.Left * transformToDevice.M11;
                    double windowWidthPhysical = this.Width * transformToDevice.M11;

                    double windowCenterPhysical = windowLeftPhysical + (windowWidthPhysical / 2);

                    // HIGH-PRECISION CORRIDOR RECOGNITION (Locked tight to camera bezel notch tracking line dimensions)
                    double triggerZoneLeft = windowCenterPhysical - 60;
                    double triggerZoneRight = windowCenterPhysical + 60;

                    if (pt.Y <= 25 && pt.X >= triggerZoneLeft && pt.X <= triggerZoneRight)
                    {
                        if (_currentState == IslandState.Hidden)
                        {
                            if (pt.Equals(_lastMousePoint))
                            {
                                _mouseStillTicks++;
                                if (_mouseStillTicks >= 30)
                                {
                                    _mouseStillTicks = 0;
                                    ConfigureAndShowCeilingMenu();
                                }
                            }
                            else _mouseStillTicks = 0;
                        }
                    }
                    else
                    {
                        if (_currentState == IslandState.Hidden)
                        {
                            _mouseStillTicks = 0;
                            SetIslandClickable(false);
                        }
                        else if (_currentState == IslandState.CeilingPeekMenu && pt.Y > 45)
                        {
                            _selectionDwellTimer.Stop();
                            AnimateCeilingMenuTransform(-34, false);
                            _currentState = IslandState.Hidden;
                            _mouseStillTicks = 0;
                            SetIslandClickable(false);
                        }
                    }
                }
                _lastMousePoint = pt;
            }
        }

        private void ConfigureAndShowCeilingMenu()
        {
            _currentState = IslandState.CeilingPeekMenu;
            if (_isPowerActive && _isMediaActive)
            {
                SegmentPower.Visibility = Visibility.Visible; SegmentMedia.Visibility = Visibility.Visible; MenuDivider.Visibility = Visibility.Visible;
                CeilingSplitMenu.CornerRadius = new CornerRadius(0, 0, 16, 16);
                SegmentPower.CornerRadius = new CornerRadius(0, 0, 0, 16); SegmentMedia.CornerRadius = new CornerRadius(0, 0, 16, 0);
            }
            else if (_isMediaActive)
            {
                SegmentPower.Visibility = Visibility.Collapsed; MenuDivider.Visibility = Visibility.Collapsed; SegmentMedia.Visibility = Visibility.Visible;
                CeilingSplitMenu.CornerRadius = new CornerRadius(0, 0, 16, 16); SegmentMedia.CornerRadius = new CornerRadius(0, 0, 16, 16);
            }
            else
            {
                SegmentMedia.Visibility = Visibility.Collapsed; MenuDivider.Visibility = Visibility.Collapsed; SegmentPower.Visibility = Visibility.Visible;
                CeilingSplitMenu.CornerRadius = new CornerRadius(0, 0, 16, 16); SegmentPower.CornerRadius = new CornerRadius(0, 0, 16, 16);
            }

            CeilingSplitMenu.Visibility = Visibility.Visible;
            SetIslandClickable(true);
            AnimateCeilingMenuTransform(0, true);
        }

        private void SegmentPower_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _targetedSegment = "POWER";
            // FIXED: Added full explicit namespace paths to bypass System.Drawing collisions
            SegmentPower.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x25, 0x00, 0xA2, 0xFF));
            SegmentPower.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x60, 0x00, 0xA2, 0xFF));
            SegmentPower.BorderThickness = new Thickness(1, 0, 1, 1);
            _selectionDwellTimer.Stop(); _selectionDwellTimer.Start();
        }

        private void SegmentMedia_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _targetedSegment = "MEDIA";
            // FIXED: Added full explicit namespace paths to bypass System.Drawing collisions
            SegmentMedia.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x25, 0x00, 0xA2, 0xFF));
            SegmentMedia.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x60, 0x00, 0xA2, 0xFF));
            SegmentMedia.BorderThickness = new Thickness(1, 0, 1, 1);
            _selectionDwellTimer.Stop(); _selectionDwellTimer.Start();
        }

        private void SegmentGeneric_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            var border = sender as Border;
            if (border != null)
            {
                // FIXED: Explicitly mapping Brushes to System.Windows.Media path
                border.Background = System.Windows.Media.Brushes.Transparent;
                border.BorderBrush = System.Windows.Media.Brushes.Transparent;
                border.BorderThickness = new Thickness(0);
            }
            _selectionDwellTimer.Stop(); _targetedSegment = "";
        }

        private void ExecuteSegmentSelection()
        {
            string selectionToLaunch = _targetedSegment;
            _currentState = IslandState.Hidden;
            AnimateCeilingMenuTransform(-34, false);

            var delayTrigger = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            delayTrigger.Tick += (s, e) => {
                delayTrigger.Stop();
                if (selectionToLaunch == "POWER")
                {
                    SetIslandClickable(false); _timelinePoller.Stop();
                    MediaView.Visibility = Visibility.Collapsed; BatteryView.Visibility = Visibility.Visible;
                    TriggerIslandEngagement(double.NaN, double.NaN, 5000);

                    // Freeze cooldown locks if cursor is already stationary on the dashboard card bounds
                    if (IslandCapsule.IsMouseOver) _screenVisibilityCountdown.Stop();
                }
                else if (selectionToLaunch == "MEDIA")
                {
                    BatteryView.Visibility = Visibility.Collapsed; MediaView.Visibility = Visibility.Visible;
                    SetIslandClickable(true); _timelinePoller.Start();
                    TriggerIslandEngagement(double.NaN, double.NaN, 7000);

                    // Freeze cooldown locks if cursor is already stationary on the dashboard card bounds
                    if (IslandCapsule.IsMouseOver) _screenVisibilityCountdown.Stop();
                }
            };
            delayTrigger.Start();
        }

        // CURSOR PRESENCE SAFETY LOCKS
        private void IslandCapsule_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_currentState == IslandState.ActivePill)
            {
                _screenVisibilityCountdown.Stop(); // Freeze the auto-close fuse!
            }
        }

        private void IslandCapsule_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_currentState == IslandState.ActivePill)
            {
                if (MediaView.IsUserDraggingSlider) return;

                // Restart the auto-close fuse when the user moves their mouse away
                _screenVisibilityCountdown.Stop();
                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(3500);
                _screenVisibilityCountdown.Start();
            }
        }

        private void AnimateCeilingMenuTransform(double targetY, bool open)
        {
            ExponentialEase ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };
            DoubleAnimation anim = new DoubleAnimation(CeilingTranslation.Y, targetY, TimeSpan.FromMilliseconds(400)) { EasingFunction = ease };
            if (!open) anim.Completed += (s, e) => { if (_currentState != IslandState.CeilingPeekMenu) CeilingSplitMenu.Visibility = Visibility.Collapsed; };
            CeilingTranslation.BeginAnimation(TranslateTransform.YProperty, anim);
        }

        private void SetIslandClickable(bool clickable)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, clickable ? (exStyle & ~WS_EX_TRANSPARENT) : (exStyle | WS_EX_TRANSPARENT));
        }

        public void TriggerIslandEngagement(double targetWidth, double targetHeight, int activeLifespanMs)
        {
            _currentState = IslandState.ActivePill;
            AnimateIslandTransform(0, targetWidth, targetHeight);
            _screenVisibilityCountdown.Stop(); _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(activeLifespanMs); _screenVisibilityCountdown.Start();
        }

        private void AnimateIslandTransform(double targetY, double targetWidth, double targetHeight)
        {
            ElasticEase liquidBounce = new ElasticEase { Oscillations = 1, Springiness = 6, EasingMode = EasingMode.EaseOut };
            ExponentialEase retractEase = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };
            IEasingFunction targetEase = (targetY == 0) ? (IEasingFunction)liquidBounce : (IEasingFunction)retractEase;
            TimeSpan duration = TimeSpan.FromMilliseconds(850);

            DoubleAnimation yAnim = new DoubleAnimation(CapsuleTranslation.Y, targetY, duration) { EasingFunction = targetEase };
            CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, yAnim);

            if (double.IsNaN(targetHeight)) { IslandCapsule.BeginAnimation(Border.HeightProperty, null); IslandCapsule.Height = double.NaN; }
            else
            {
                double cH = double.IsNaN(IslandCapsule.Height) ? IslandCapsule.ActualHeight : IslandCapsule.Height;
                DoubleAnimation hAnim = new DoubleAnimation(cH, targetHeight, duration) { EasingFunction = targetEase };
                IslandCapsule.BeginAnimation(Border.HeightProperty, hAnim);
            }

            if (double.IsNaN(targetWidth)) { IslandCapsule.BeginAnimation(Border.WidthProperty, null); IslandCapsule.Width = double.NaN; }
            else
            {
                double cW = double.IsNaN(IslandCapsule.Width) ? IslandCapsule.ActualWidth : IslandCapsule.Width;
                DoubleAnimation wAnim = new DoubleAnimation(cW, targetWidth, duration) { EasingFunction = targetEase };
                IslandCapsule.BeginAnimation(Border.WidthProperty, wAnim);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
        }

        private void CenterIslandOnDisplay()
        {
            this.Top = 0; this.Left = (SystemParameters.PrimaryScreenWidth / 2) - (this.Width / 2);
        }
    }
}