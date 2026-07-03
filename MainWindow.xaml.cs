using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

            _mediaMonitor = new MediaMonitor(packet =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    dynamic p = packet;
                    var session = _mediaMonitor?.CurrentSession;
                    string currentAppId = session?.SourceAppUserModelId ?? "";

                    _isMediaActive = (session != null);

                    string titleStr = ((string)p.Title);
                    string upperTitle = titleStr.ToUpper();

                    if (upperTitle.StartsWith("AD ") || upperTitle.Contains("ADVERTISEMENT") || titleStr == "Advertisement")
                    {
                        return;
                    }

                    string cleanedTitle = Regex.Replace(titleStr, @"^\(\d+\)\s*", "").Trim().ToUpper();
                    if (cleanedTitle == "YOUTUBE" || cleanedTitle == "HOME - YOUTUBE" || cleanedTitle == "SUBSCRIPTIONS - YOUTUBE")
                    {
                        return;
                    }

                    if (session != null)
                    {
                        var timeline = session.GetTimelineProperties();
                        if ((timeline == null || timeline.EndTime.TotalSeconds <= 0) && !p.IsPlaying)
                        {
                            return;
                        }
                    }

                    if (IslandCapsule.IsMouseOver || MediaView.IsUserDraggingSlider)
                    {
                        MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying);
                        return;
                    }

                    if (p.IsPlaying)
                    {
                        // HIDE SEMICIRCLE: Pull notch out of the view spectrum immediately on tracking alerts
                        ExecuteNotchRetract(instantly: true);

                        BatteryView.Visibility = Visibility.Collapsed;
                        MediaView.Visibility = Visibility.Visible;
                        MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying);

                        _timelinePoller.Stop();
                        _timelinePoller.Start(); // Re-engage tracking clock metrics

                        if (currentAppId != _lastActiveAppId || p.Title != _lastTrackTitle)
                        {
                            _lastActiveAppId = currentAppId;
                            _lastTrackTitle = p.Title;

                            MediaView.ApplyInterfaceState(showDetailedPostcard: false);

                            MediaView.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                            double cleanWidth = Math.Max(260, MediaView.DesiredSize.Width + 32);

                            TriggerIslandEngagement(cleanWidth, double.NaN, 6000);
                        }
                    }
                    else
                    {
                        MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying);
                    }
                }));
            });

            MediaView.LinkMediaMonitor(_mediaMonitor);

            _powerMonitor = new PowerMonitor((packet) =>
            {
                bool explicitlyShouldAlert = packet.IsCharging || packet.BatteryPercentage <= 20;
                _isPowerActive = explicitlyShouldAlert;

                if (explicitlyShouldAlert)
                {
                    _timelinePoller.Stop();
                    ExecuteNotchRetract(instantly: true); // Force hide semicircle notch

                    MediaView.Visibility = Visibility.Collapsed;
                    BatteryView.Visibility = Visibility.Visible;
                    BatteryView.UpdatePowerDisplay(packet.IsCharging, packet.BatteryPercentage);

                    BatteryView.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                    double cleanWidth = Math.Max(230, BatteryView.DesiredSize.Width + 32);

                    TriggerIslandEngagement(cleanWidth, double.NaN, 4000);
                }
            });

            this.Loaded += (s, e) => { _mouseCeilingPoller.Start(); _powerMonitor.VerifyCurrentPowerState(); };
        }

        private void IslandCapsule_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            CapsuleScale.CenterX = e.NewSize.Width / 2.0;
            CapsuleScale.CenterY = e.NewSize.Height / 2.0;
        }

        private void IslandCapsule_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_currentState == IslandState.ActivePill && MediaView.Visibility == Visibility.Visible && !MediaView.IsDetailedModeActive)
            {
                e.Handled = true;
                ExecutePillToPostcardMorph();
            }
        }

        public void ExecutePillToPostcardMorph()
        {
            CapsuleScale.ScaleX = 0.6;
            CapsuleScale.ScaleY = 1.3;

            CubicEase snapEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation restoreX = new DoubleAnimation(0.6, 1.0, TimeSpan.FromMilliseconds(500)) { EasingFunction = snapEase };
            DoubleAnimation restoreY = new DoubleAnimation(1.3, 1.0, TimeSpan.FromMilliseconds(500)) { EasingFunction = snapEase };

            CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, restoreX);
            CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, restoreY);

            CubicEase softCurve = new CubicEase { EasingMode = EasingMode.EaseInOut };
            DoubleAnimation slideUpAnim = new DoubleAnimation(CapsuleTranslation.Y, -55, TimeSpan.FromMilliseconds(220)) { EasingFunction = softCurve };

            slideUpAnim.Completed += (s, e) =>
            {
                ExecuteNotchRetract(instantly: true); // Ensure notch stays hidden when expanding
                MediaView.ApplyInterfaceState(showDetailedPostcard: true);
                _currentState = IslandState.ActivePill;
                AnimateIslandTransform(0, 370, double.NaN);

                _screenVisibilityCountdown.Stop();
                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(8000);
                _screenVisibilityCountdown.Start();
            };

            CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, slideUpAnim);
        }

        private void SetupTimerArchitectures()
        {
            _mouseCeilingPoller = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _mouseCeilingPoller.Tick += PollMouseCeilingIntersects;

            _selectionDwellTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _selectionDwellTimer.Tick += (s, e) => { _selectionDwellTimer.Stop(); ExecuteSegmentSelection(); };

            _screenVisibilityCountdown = new DispatcherTimer();
            _screenVisibilityCountdown.Tick += (s, e) => {
                if (MediaView.IsUserDraggingSlider) return;
                if (IslandCapsule.IsMouseOver) return; // Keep window open if the mouse stays hovered inside

                _screenVisibilityCountdown.Stop();
                _timelinePoller.Stop();
                _currentState = IslandState.Hidden;

                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseIn };
                TimeSpan duration = TimeSpan.FromMilliseconds(450);

                // LIQUID DROPLET MORPH PHYSICS: Pinch horizontally (0.3) and stretch vertically (1.5) 
                // as the island slides upwards, creating a clean watery absorption effect.
                DoubleAnimation yAnim = new DoubleAnimation(CapsuleTranslation.Y, -65, duration) { EasingFunction = ease };
                DoubleAnimation scaleXAnim = new DoubleAnimation(CapsuleScale.ScaleX, 0.3, duration) { EasingFunction = ease };
                DoubleAnimation scaleYAnim = new DoubleAnimation(CapsuleScale.ScaleY, 1.5, duration) { EasingFunction = ease };

                yAnim.Completed += (snd, args) =>
                {
                    // Collapse layout parameters only AFTER the water drop merging animation completes
                    BatteryView.Visibility = Visibility.Collapsed;
                    MediaView.Visibility = Visibility.Collapsed;
                    MediaView.ForceCapsuleCollapse();

                    CapsuleScale.ScaleX = 1.0;
                    CapsuleScale.ScaleY = 1.0;

                    AnimateIslandTransform(-65, 35, 35);
                    ExecuteNotchRestore(); // Smoothly drops the semicircle notch back into place
                };

                CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, yAnim);
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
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
                        if (timeline != null)
                        {
                            TimeSpan passed = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                            var pb = session.GetPlaybackInfo();
                            bool isPlaying = pb != null && pb.PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

                            TimeSpan livePos = timeline.Position;
                            if (isPlaying) livePos += passed;

                            if (timeline.EndTime.TotalSeconds > 0)
                            {
                                if (livePos > timeline.EndTime) livePos = timeline.EndTime;
                                if (livePos < TimeSpan.Zero) livePos = TimeSpan.Zero;
                                double pct = (livePos.TotalSeconds / timeline.EndTime.TotalSeconds) * 100;
                                MediaView.UpdateTimelineUI(livePos, timeline.EndTime, pct);
                            }
                            else
                            {
                                MediaView.UpdateTimelineUI(livePos, TimeSpan.Zero, 100);
                            }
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

                    double triggerZoneLeft = windowCenterPhysical - 40;
                    double triggerZoneRight = windowCenterPhysical + 40;

                    if (pt.Y <= 20 && pt.X >= triggerZoneLeft && pt.X <= triggerZoneRight)
                    {
                        if (_currentState == IslandState.Hidden)
                        {
                            if (pt.Equals(_lastMousePoint))
                            {
                                _mouseStillTicks++;
                                if (_mouseStillTicks >= 20)
                                {
                                    _mouseStillTicks = 0;
                                    ConfigureAndShowCeilingMenu();
                                }
                            }
                            else _lastMousePoint = pt;
                        }
                    }
                    else
                    {
                        _mouseStillTicks = 0; // Hard zero reset
                    }
                }
                _lastMousePoint = pt;
            }
        }

        private void ConfigureAndShowCeilingMenu()
        {
            _currentState = IslandState.CeilingPeekMenu;
            ExecuteNotchRetract(instantly: true); // Semicircle retracts instantly when menu rolls down

            if (_isPowerActive && _isMediaActive)
            {
                SegmentPower.Visibility = Visibility.Visible; SegmentMedia.Visibility = Visibility.Visible; MenuDivider.Visibility = Visibility.Visible;
                CeilingSplitMenu.Width = 140;
            }
            else if (_isMediaActive)
            {
                SegmentPower.Visibility = Visibility.Collapsed; MenuDivider.Visibility = Visibility.Collapsed; SegmentMedia.Visibility = Visibility.Visible;
                CeilingSplitMenu.Width = 70;
            }
            else
            {
                SegmentMedia.Visibility = Visibility.Collapsed; MenuDivider.Visibility = Visibility.Collapsed; SegmentPower.Visibility = Visibility.Visible;
                CeilingSplitMenu.Width = 70;
            }

            CeilingSplitMenu.Visibility = Visibility.Visible;
            AnimateCeilingMenuTransform(0, true);
        }

        private void CeilingSplitMenu_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _selectionDwellTimer.Stop();
            _targetedSegment = "";

            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseInOut };
            DoubleAnimation menuCollapse = new DoubleAnimation(CeilingTranslation.Y, -45, TimeSpan.FromMilliseconds(300)) { EasingFunction = curve };

            menuCollapse.Completed += (ev, args) =>
            {
                CeilingSplitMenu.Visibility = Visibility.Collapsed;
                _currentState = IslandState.Hidden;
                ExecuteNotchRestore();
            };
            CeilingTranslation.BeginAnimation(TranslateTransform.YProperty, menuCollapse);
        }

        private void SegmentPower_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _targetedSegment = "POWER";
            SegmentPower.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x25, 0x00, 0xA2, 0xFF));
            _selectionDwellTimer.Stop(); _selectionDwellTimer.Start();
        }

        private void SegmentMedia_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _targetedSegment = "MEDIA";
            SegmentMedia.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x25, 0x00, 0xA2, 0xFF));
            _selectionDwellTimer.Stop(); _selectionDwellTimer.Start();
        }

        private void SegmentGeneric_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            var border = sender as Border;
            if (border != null)
            {
                border.Background = System.Windows.Media.Brushes.Transparent;
            }
            _selectionDwellTimer.Stop();
            _targetedSegment = "";
        }

        private void ExecuteSegmentSelection()
        {
            string selectionToLaunch = _targetedSegment;
            _targetedSegment = "";
            _currentState = IslandState.Hidden;
            AnimateCeilingMenuTransform(-45, false);

            var delayTrigger = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            delayTrigger.Tick += (s, e) => {
                delayTrigger.Stop();
                if (selectionToLaunch == "POWER")
                {
                    ExecuteNotchRetract(instantly: true); // Force hide semicircle notch
                    _timelinePoller.Stop();
                    MediaView.Visibility = Visibility.Collapsed; BatteryView.Visibility = Visibility.Visible;

                    BatteryView.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                    double cleanWidth = Math.Max(230, BatteryView.DesiredSize.Width + 32);

                    TriggerIslandEngagement(cleanWidth, double.NaN, 5000);

                    if (IslandCapsule.IsMouseOver) _screenVisibilityCountdown.Stop();
                }
                else if (selectionToLaunch == "MEDIA")
                {
                    ExecuteNotchRetract(instantly: true); // Force hide semicircle notch
                    BatteryView.Visibility = Visibility.Collapsed; MediaView.Visibility = Visibility.Visible;

                    _timelinePoller.Stop();
                    _timelinePoller.Start(); // Re-engage track time updates immediately

                    MediaView.ApplyInterfaceState(showDetailedPostcard: false);

                    MediaView.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                    double cleanWidth = Math.Max(260, MediaView.DesiredSize.Width + 32);

                    TriggerIslandEngagement(cleanWidth, double.NaN, 7000);

                    if (IslandCapsule.IsMouseOver) _screenVisibilityCountdown.Stop();
                }
                else
                {
                    ExecuteNotchRestore();
                }
            };
            delayTrigger.Start();
        }

        private void IslandCapsule_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_currentState == IslandState.ActivePill)
            {
                _screenVisibilityCountdown.Stop();
            }
        }

        private void IslandCapsule_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_currentState == IslandState.ActivePill)
            {
                if (MediaView.IsUserDraggingSlider) return;

                _screenVisibilityCountdown.Stop();
                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(1500);
                _screenVisibilityCountdown.Start();
            }
        }

        private void AnimateCeilingMenuTransform(double targetY, bool open)
        {
            CubicEase softEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation anim = new DoubleAnimation(CeilingTranslation.Y, targetY, TimeSpan.FromMilliseconds(500)) { EasingFunction = softEase };
            if (!open) anim.Completed += (s, e) => { if (_currentState != IslandState.CeilingPeekMenu) CeilingSplitMenu.Visibility = Visibility.Collapsed; };
            CeilingTranslation.BeginAnimation(TranslateTransform.YProperty, anim);
        }

        private void ExecuteNotchRetract(bool instantly)
        {
            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation retract = new DoubleAnimation(NotchTranslation.Y, -25, instantly ? TimeSpan.Zero : TimeSpan.FromMilliseconds(120)) { EasingFunction = curve };
            NotchTranslation.BeginAnimation(TranslateTransform.YProperty, retract);
        }

        private void ExecuteNotchRestore()
        {
            if (_currentState != IslandState.Hidden) return;
            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation restore = new DoubleAnimation(NotchTranslation.Y, 0, TimeSpan.FromMilliseconds(400)) { EasingFunction = curve };
            NotchTranslation.BeginAnimation(TranslateTransform.YProperty, restore);
        }

        public void TriggerIslandEngagement(double targetWidth, double targetHeight, int activeLifespanMs)
        {
            _currentState = IslandState.ActivePill;

            CapsuleScale.ScaleX = 0.5;
            CapsuleScale.ScaleY = 1.4;

            CubicEase snapEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation restoreX = new DoubleAnimation(0.5, 1.0, TimeSpan.FromMilliseconds(750)) { EasingFunction = snapEase };
            DoubleAnimation restoreY = new DoubleAnimation(1.4, 1.0, TimeSpan.FromMilliseconds(750)) { EasingFunction = snapEase };

            CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, restoreX);
            CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, restoreY);

            AnimateIslandTransform(0, targetWidth, targetHeight);
            _screenVisibilityCountdown.Stop(); _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(activeLifespanMs); _screenVisibilityCountdown.Start();
        }

        private void AnimateIslandTransform(double targetY, double targetWidth, double targetHeight)
        {
            CubicEase liquidDropletEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan duration = TimeSpan.FromMilliseconds(950);

            DoubleAnimation yAnim = new DoubleAnimation(CapsuleTranslation.Y, targetY, duration) { EasingFunction = liquidDropletEase };
            CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, yAnim);

            if (double.IsNaN(targetHeight)) { IslandCapsule.BeginAnimation(Border.HeightProperty, null); IslandCapsule.Height = double.NaN; }
            else
            {
                double cH = double.IsNaN(IslandCapsule.Height) ? IslandCapsule.ActualHeight : IslandCapsule.Height;
                DoubleAnimation hAnim = new DoubleAnimation(cH, targetHeight, duration) { EasingFunction = liquidDropletEase };
                IslandCapsule.BeginAnimation(Border.HeightProperty, hAnim);
            }

            if (double.IsNaN(targetWidth)) { IslandCapsule.BeginAnimation(Border.WidthProperty, null); IslandCapsule.Width = double.NaN; }
            else
            {
                double cW = double.IsNaN(IslandCapsule.Width) ? IslandCapsule.ActualWidth : IslandCapsule.Width;
                DoubleAnimation wAnim = new DoubleAnimation(cW, targetWidth, duration) { EasingFunction = liquidDropletEase };
                IslandCapsule.BeginAnimation(Border.WidthProperty, wAnim);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW);
        }

        private void CenterIslandOnDisplay()
        {
            this.Top = 0; this.Left = (SystemParameters.PrimaryScreenWidth / 2) - (this.Width / 2);
        }
    }
}