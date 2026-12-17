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
using Windows.Media.Control;

namespace Winsland
{
    public enum AppPriority { None = 0, PassiveStatus = 1, ActiveMedia = 2 }
    public enum IslandState { Hidden, CeilingPeekMenu, ActivePill }

    public partial class MainWindow : Window
    {
        private PowerMonitor _powerMonitor;
        private MediaMonitor _mediaMonitor;
        private NotificationMonitor _notificationMonitor;

        private IslandState _currentState = IslandState.Hidden;
        private string _lastActiveAppId = "";
        private string _lastTrackTitle = "";
        private string _lastArtist = "";
        private string _lastCleanedTrackTitle = "";
        private string _targetedSegment = "";
        private bool _lastPlayState = false;
        private bool? _lastChargingState = null;

        private bool _isMediaActive = false;
        private bool _isPowerActive = true;
        private bool _deferMediaTrigger = false;
        private double _deferredMediaWidth = 0;
        private bool _isInitialized = false;
        private int _islandStateVersion = 0;

        private int _activeModuleIndex = 0;

        private readonly System.Collections.Generic.List<IIslandModule> _modules = new();
        private readonly System.Collections.Generic.Dictionary<string, IIslandModule> _segmentNameToModule = new(StringComparer.OrdinalIgnoreCase);

        private DispatcherTimer _notchHoverDwellTimer;
        private DispatcherTimer _selectionDwellTimer;
        private DispatcherTimer _screenVisibilityCountdown;
        private DispatcherTimer _timelinePoller;
        private DispatcherTimer _ceilingMouseLeaveTimer;
        private DispatcherTimer _browserMediaDebounceTimer;
        private Action? _pendingBrowserMediaPopup;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public MainWindow()
        {
            InitializeComponent();
            
            _notchHoverDwellTimer = new DispatcherTimer();
            _selectionDwellTimer = new DispatcherTimer();
            _screenVisibilityCountdown = new DispatcherTimer();
            _timelinePoller = new DispatcherTimer();
            _ceilingMouseLeaveTimer = new DispatcherTimer();
            _browserMediaDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _browserMediaDebounceTimer.Tick += (s, e) =>
            {
                _browserMediaDebounceTimer.Stop();
                var action = _pendingBrowserMediaPopup;
                _pendingBrowserMediaPopup = null;
                action?.Invoke();
            };

            SetupTimerArchitectures();

            // Dynamic size initialization
            this.Loaded += (s, e) => {
                SetWindowSizeAndCenter(37, 18);
                this.UpdateLayout();
                _isInitialized = true;
                _powerMonitor?.VerifyCurrentPowerState();
                _mediaMonitor?.SyncActiveSessionProperties();
            };

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;

            _mediaMonitor = new MediaMonitor(packet =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_isInitialized || !this.IsLoaded) return;

                    dynamic p = packet;
                    var session = _mediaMonitor?.CurrentSession;
                    string currentAppId = session?.SourceAppUserModelId ?? "";

                    _isMediaActive = (session != null);
                    MediaView.SetActiveSessionState(_isMediaActive);

                    string titleStr = ((string)p.Title) ?? "";
                    string artistStr = ((string)p.Artist) ?? "";
                    string upperTitle = titleStr.Trim().ToUpperInvariant();
                    string upperArtist = artistStr.Trim().ToUpperInvariant();
                    bool isBrowserSession = IsBrowserAppId(currentAppId);

                    if (IsAdMedia(upperTitle, upperArtist))
                    {
                        _browserMediaDebounceTimer.Stop();
                        _pendingBrowserMediaPopup = null;
                        if (_currentState != IslandState.Hidden && MediaView.Visibility == Visibility.Visible)
                        {
                            CollapseActiveIsland();
                        }
                        return;
                    }

                    string cleanedTitle = Regex.Replace(titleStr, @"^\(\d+\)\s*", "").Trim().ToUpper();
                    if (cleanedTitle == "YOUTUBE" || cleanedTitle == "HOME - YOUTUBE" || cleanedTitle == "SUBSCRIPTIONS - YOUTUBE")
                    {
                        _browserMediaDebounceTimer.Stop();
                        _pendingBrowserMediaPopup = null;
                        return;
                    }

                    if (string.IsNullOrEmpty(titleStr))
                    {
                        _browserMediaDebounceTimer.Stop();
                        _pendingBrowserMediaPopup = null;
                        _lastCleanedTrackTitle = "";
                        _lastActiveAppId = "";
                        _lastTrackTitle = "";

                        if (_currentState != IslandState.Hidden)
                        {
                            CollapseActiveIsland();
                        }
                        return;
                    }

                    if (session != null)
                    {
                        var timeline = session.GetTimelineProperties();
                        double endSeconds = timeline?.EndTime.TotalSeconds ?? 0;

                        if (endSeconds <= 0 && (!p.IsPlaying || (isBrowserSession && string.IsNullOrWhiteSpace(artistStr))))
                        {
                            _browserMediaDebounceTimer.Stop();
                            _pendingBrowserMediaPopup = null;
                            return;
                        }

                        // YouTube pre-roll/mid-roll ads often report <= 45s with no channel/artist
                        if (isBrowserSession && endSeconds > 0 && endSeconds <= 45 && string.IsNullOrWhiteSpace(artistStr))
                        {
                            _browserMediaDebounceTimer.Stop();
                            _pendingBrowserMediaPopup = null;
                            if (_currentState != IslandState.Hidden && MediaView.Visibility == Visibility.Visible)
                            {
                                CollapseActiveIsland();
                            }
                            return;
                        }
                    }

                    if (IslandCapsule.IsMouseOver || MediaView.IsUserDraggingSlider)
                    {
                        MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying, p.Thumbnail);
                        return;
                    }

                    bool trackChanged = (cleanedTitle != _lastCleanedTrackTitle || currentAppId != _lastActiveAppId);
                    bool playStateChanged = p.IsPlaying != _lastPlayState;
                    _lastPlayState = p.IsPlaying;

                    bool shouldPopUp = trackChanged;

                    if (shouldPopUp)
                    {
                        Action showMediaPill = () =>
                        {
                            if (!_isInitialized || !this.IsLoaded) return;

                            _lastCleanedTrackTitle = cleanedTitle;
                            _lastActiveAppId = currentAppId;
                            _lastTrackTitle = p.Title;
                            _lastArtist = p.Artist;

                            ExecuteNotchRetract(instantly: true);

                            if (BatteryView.Visibility == Visibility.Visible)
                            {
                                MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying, p.Thumbnail);
                                MediaView.ApplyInterfaceState(showDetailedPostcard: false);
                                _deferredMediaWidth = MediaView.MeasureDesiredPillWidth();
                                _deferMediaTrigger = true;
                                return;
                            }

                            BatteryView.Visibility = Visibility.Collapsed;
                            WhatsAppView.Visibility = Visibility.Collapsed;
                            IdleStatusView.Visibility = Visibility.Collapsed;
                            MediaView.Visibility = Visibility.Visible;
                            MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying, p.Thumbnail);
                            MediaView.ApplyInterfaceState(showDetailedPostcard: false);

                            _timelinePoller.Stop();

                            double cleanWidth = MediaView.MeasureDesiredPillWidth();

                            TriggerIslandEngagement(cleanWidth, 54, 6000);
                        };

                        if (isBrowserSession)
                        {
                            // Debounce 1.2s so quick YouTube Home thumbnail hover previews don't pop up the island
                            _browserMediaDebounceTimer.Stop();
                            _pendingBrowserMediaPopup = showMediaPill;
                            _browserMediaDebounceTimer.Start();
                        }
                        else
                        {
                            showMediaPill();
                        }
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(p.Title))
                        {
                            if (_currentState != IslandState.Hidden)
                            {
                                CollapseActiveIsland();
                            }
                            return;
                        }

                        _lastTrackTitle = p.Title;
                        _lastArtist = p.Artist;
                        MediaView.UpdateMediaDetails(p.Title, p.Artist, p.IsPlaying, p.Thumbnail);

                        if (_currentState != IslandState.Hidden)
                        {
                            if (!p.IsPlaying && _currentState == IslandState.ActivePill)
                            {
                                _screenVisibilityCountdown.Stop();
                                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(2000);
                                _screenVisibilityCountdown.Start();
                            }
                        }
                    }
                }));
            });

            MediaView.LinkMediaMonitor(_mediaMonitor);

            _powerMonitor = new PowerMonitor((packet) =>
            {
                if (!_isInitialized || !this.IsLoaded) return;
                bool chargingRemoved = (_lastChargingState == true && !packet.IsCharging);
                _lastChargingState = packet.IsCharging;
                MediaView.UpdateHeaderPower(packet.IsCharging, packet.BatteryPercentage);
                WhatsAppView.UpdateHeaderPower(packet.IsCharging, packet.BatteryPercentage);
                IdleStatusView.UpdatePower(packet.IsCharging, packet.BatteryPercentage);

                bool explicitlyShouldAlert = packet.IsCharging || packet.BatteryPercentage <= 30 || chargingRemoved;
                _isPowerActive = explicitlyShouldAlert;

                if (explicitlyShouldAlert)
                {
                    _timelinePoller.Stop();
                    ExecuteNotchRetract(instantly: true); // Force hide semicircle notch

                    MediaView.Visibility = Visibility.Collapsed;
                    WhatsAppView.Visibility = Visibility.Collapsed;
                    IdleStatusView.Visibility = Visibility.Collapsed;
                    BatteryView.Visibility = Visibility.Visible;
                    BatteryView.UpdatePowerDisplay(packet.IsCharging, packet.BatteryPercentage);

                    BatteryView.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                    double cleanWidth = Math.Max(230, BatteryView.DesiredSize.Width + 32);

                    TriggerIslandEngagement(cleanWidth, 54, 4000);
                }
            });

            _notificationMonitor = new NotificationMonitor((packet) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_isInitialized || !this.IsLoaded) return;

                    _timelinePoller.Stop();
                    ExecuteNotchRetract(instantly: true);

                    BatteryView.Visibility = Visibility.Collapsed;
                    MediaView.Visibility = Visibility.Collapsed;
                    IdleStatusView.Visibility = Visibility.Collapsed;
                    WhatsAppView.Visibility = Visibility.Visible;
                    WhatsAppView.UpdateMessage(packet);

                    double cleanWidth = WhatsAppView.MeasureDesiredPillWidth();
                    TriggerIslandEngagement(cleanWidth, 54, 7000);
                }));
            });

            WhatsAppView.LinkNotificationMonitor(_notificationMonitor);
            WhatsAppView.ReplySubmitted += () => CollapseActiveIsland();

            BatteryView.UpdatePowerDisplay(isCharging: false, percentage: 100);
            MediaView.UpdateHeaderPower(isCharging: false, percentage: 100);
            WhatsAppView.UpdateHeaderPower(isCharging: false, percentage: 100);
            IdleStatusView.UpdatePower(isCharging: false, percentage: 100);

            RegisterModule(BatteryView);
            RegisterModule(WhatsAppView);
            RegisterModule(MediaView);

            this.Closed += (s, e) =>
            {
                _powerMonitor?.Disconnect();
                _mediaMonitor?.Disconnect();
                _notificationMonitor?.Disconnect();
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
            };
        }

        private static bool IsBrowserAppId(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return false;
            return appId.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                   appId.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
                   appId.Contains("brave", StringComparison.OrdinalIgnoreCase) ||
                   appId.Contains("firefox", StringComparison.OrdinalIgnoreCase) ||
                   appId.Contains("opera", StringComparison.OrdinalIgnoreCase) ||
                   appId.Contains("vivaldi", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAdMedia(string upperTitle, string upperArtist)
        {
            return upperTitle.StartsWith("AD ") ||
                   upperTitle.StartsWith("AD:") ||
                   upperTitle.StartsWith("AD ·") ||
                   upperTitle.StartsWith("AD •") ||
                   upperTitle.Contains("ADVERTISEMENT") ||
                   upperTitle.Contains("SPONSORED") ||
                   upperTitle.Contains("VIDEO WILL PLAY AFTER AD") ||
                   upperArtist == "ADVERTISEMENT" ||
                   upperArtist == "SPONSORED";
        }

        private void RegisterModule(IIslandModule module)
        {
            _modules.Add(module);
            _segmentNameToModule[module.Name] = module;
        }

        private System.Collections.Generic.List<IIslandModule> GetOrderedModules()
        {
            // Only include genuinely active modules (e.g., Media, Timer); Battery shows only on power-state alerts
            var ordered = new System.Collections.Generic.List<IIslandModule>();
            foreach (var m in _modules)
            {
                if (m == BatteryView) continue;
                if (m.IsActive && !ordered.Contains(m))
                    ordered.Add(m);
            }
            return ordered;
        }

        private void UpdatePageIndicator(int activeIndex, int totalCount)
        {
            if (totalCount <= 1)
            {
                PageIndicatorPanel.Visibility = Visibility.Collapsed;
                PageIndicatorPanel.Children.Clear();
                return;
            }

            PageIndicatorPanel.Children.Clear();
            for (int i = 0; i < totalCount; i++)
            {
                bool isActive = (i == activeIndex);
                var dot = new Border
                {
                    Width = 4,
                    Height = isActive ? 10 : 4,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 2, 0, 2),
                    Background = new SolidColorBrush(isActive
                        ? System.Windows.Media.Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8)
                        : System.Windows.Media.Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF))
                };
                PageIndicatorPanel.Children.Add(dot);
            }
            PageIndicatorPanel.Visibility = Visibility.Visible;
        }

        private void AnimateModuleScrollEntrance(FrameworkElement visual, int scrollDirection)
        {
            if (scrollDirection == 0) return;

            var translate = visual.RenderTransform as TranslateTransform;
            if (translate == null)
            {
                translate = new TranslateTransform();
                visual.RenderTransform = translate;
            }

            double startY = scrollDirection > 0 ? 18.0 : -18.0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(220);

            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 0.0, duration) { EasingFunction = ease });
            visual.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
        }

        private void OpenModuleCard(IIslandModule module, int lifespanMs, int scrollDirection = 0)
        {
            _islandStateVersion++;
            bool wasHidden = (_currentState == IslandState.Hidden);
            IdleStatusView.Visibility = Visibility.Collapsed;
            foreach (var m in _modules)
            {
                if (m != module)
                    m.Visual.Visibility = Visibility.Collapsed;
            }

            module.Visual.Visibility = Visibility.Visible;
            ExecuteNotchRetract(instantly: true);
            _currentState = IslandState.ActivePill;

            var ordered = GetOrderedModules();
            int idx = ordered.IndexOf(module);
            UpdatePageIndicator(idx >= 0 ? idx : 0, ordered.Count);

            if (module == MediaView || module == WhatsAppView)
            {
                if (module == MediaView)
                {
                    _timelinePoller.Start();
                    MediaView.UpdateMediaDetails(_lastTrackTitle, _lastArtist, _lastPlayState, null);
                    MediaView.ApplyInterfaceState(showDetailedPostcard: true, instant: wasHidden);
                }
                else
                {
                    _timelinePoller.Stop();
                    WhatsAppView.ApplyInterfaceState(showDetailedPostcard: true);
                }

                if (wasHidden)
                {
                    SetWindowSizeAndCenter(390, 210);
                    IslandCapsule.BeginAnimation(Border.WidthProperty, null);
                    IslandCapsule.BeginAnimation(Border.HeightProperty, null);
                    IslandCapsule.Width = 370;
                    IslandCapsule.Height = double.NaN;

                    var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
                    CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, null);
                    CapsuleTranslation.Y = 0;
                    TimeSpan enterDuration = TimeSpan.FromMilliseconds(450);
                    CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.0, 1.0, enterDuration) { EasingFunction = easeOut });
                    CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.0, 1.0, enterDuration) { EasingFunction = easeOut });
                }
                else
                {
                    AnimateWindowBounds(390, 210, TimeSpan.FromMilliseconds(260));
                    AnimateIslandTransform(0, 370, double.NaN);
                }

                StartAmbientSweep();
                _screenVisibilityCountdown.Stop();
                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(lifespanMs);
                _screenVisibilityCountdown.Start();
            }
            else
            {
                _timelinePoller.Stop();
                module.ResetToPillState();
                double targetWidth = module.MeasureDesiredPillWidth();
                TriggerIslandEngagement(targetWidth, 54, lifespanMs);
            }

            AnimateModuleScrollEntrance(module.Visual, scrollDirection);
            module.AlertHandled();
        }

        private void OpenPostcardFromNotch()
        {
            var ordered = GetOrderedModules();
            if (ordered.Count == 0)
            {
                foreach (var m in _modules)
                    m.Visual.Visibility = Visibility.Collapsed;

                IdleStatusView.Visibility = Visibility.Visible;
                UpdatePageIndicator(0, 0);
                double idleWidth = IdleStatusView.MeasureDesiredPillWidth();
                TriggerIslandEngagement(idleWidth, 42, 4500);
                return;
            }

            _activeModuleIndex = 0;
            OpenModuleCard(ordered[0], 6000);
        }

        private void IslandCapsule_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_currentState != IslandState.ActivePill) return;
            var ordered = GetOrderedModules();
            if (ordered.Count <= 1) return;

            int step = e.Delta < 0 ? 1 : -1;
            _activeModuleIndex = (_activeModuleIndex + step + ordered.Count) % ordered.Count;
            e.Handled = true;
            OpenModuleCard(ordered[_activeModuleIndex], 6000, scrollDirection: step);
        }

        private void ActivateModule(IIslandModule module, int lifespanMs)
        {
            foreach (var m in _modules)
            {
                if (m != module)
                    m.Visual.Visibility = Visibility.Collapsed;
            }

            module.Visual.Visibility = Visibility.Visible;

            if (module == MediaView && _mediaMonitor != null)
            {
                var session = _mediaMonitor.CurrentSession;
                if (session == null)
                {
                    CollapseCeilingMenu(restoreNotch: true);
                    return;
                }

                MediaView.UpdateMediaDetails(_lastTrackTitle, _lastArtist, _lastPlayState, null);
            }

            module.ResetToPillState();

            ExecuteNotchRetract(instantly: true);

            double targetWidth = module.MeasureDesiredPillWidth();
            TriggerIslandEngagement(targetWidth, 54, lifespanMs);
            module.AlertHandled();
        }


        private void IslandCapsule_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_currentState == IslandState.ActivePill && MediaView.Visibility == Visibility.Visible && !MediaView.IsDetailedModeActive)
            {
                if (e.OriginalSource is DependencyObject depObj)
                {
                    var parent = depObj;
                    while (parent != null && parent != IslandCapsule)
                    {
                        if (parent is System.Windows.Controls.Primitives.ButtonBase)
                        {
                            return;
                        }
                        parent = VisualTreeHelper.GetParent(parent);
                    }
                }

                e.Handled = true;
                ExecutePillToPostcardMorph();
            }
            else if (_currentState == IslandState.ActivePill && WhatsAppView.Visibility == Visibility.Visible && !WhatsAppView.IsDetailedModeActive)
            {
                e.Handled = true;
                OpenModuleCard(WhatsAppView, 10000);
            }
        }

        public void ExecutePillToPostcardMorph()
        {
            AnimateWindowBounds(380, 190, TimeSpan.FromMilliseconds(300));
            _timelinePoller.Start();

            var morphSqueezeX = new DoubleAnimation(1.0, 0.85, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            var morphSqueezeY = new DoubleAnimation(1.0, 0.8, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };

            morphSqueezeY.Completed += (s, e) =>
            {
                var morphStretchX = new DoubleAnimation(0.85, 1.0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
                var morphStretchY = new DoubleAnimation(0.8, 1.0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };

                CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, morphStretchX);
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, morphStretchY);
            };

            CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, morphSqueezeX);
            CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, morphSqueezeY);

            CubicEase softCurve = new CubicEase { EasingMode = EasingMode.EaseInOut };
            DoubleAnimation slideUpAnim = new DoubleAnimation(CapsuleTranslation.Y, -55, TimeSpan.FromMilliseconds(300)) { EasingFunction = softCurve };

            slideUpAnim.Completed += (s, e) =>
            {
                ExecuteNotchRetract(instantly: true);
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
            _notchHoverDwellTimer.Interval = TimeSpan.FromMilliseconds(200);
            _notchHoverDwellTimer.Tick += (s, e) =>
            {
                _notchHoverDwellTimer.Stop();
                if (_currentState == IslandState.Hidden)
                    OpenPostcardFromNotch();
            };

            _selectionDwellTimer.Interval = TimeSpan.FromSeconds(1.8);
            _selectionDwellTimer.Tick += (s, e) => { _selectionDwellTimer.Stop(); ExecuteSegmentSelection(); };

            _ceilingMouseLeaveTimer.Interval = TimeSpan.FromSeconds(1.8);
            _ceilingMouseLeaveTimer.Tick += (s, e) =>
            {
                _ceilingMouseLeaveTimer.Stop();
                if (_currentState == IslandState.CeilingPeekMenu && !CeilingSplitMenu.IsMouseOver)
                {
                    CollapseCeilingMenu(restoreNotch: true);
                }
            };

            _screenVisibilityCountdown.Tick += (s, e) => {
                if (MediaView.IsUserDraggingSlider) return;
                if (IslandCapsule.IsMouseOver) return;
                CollapseActiveIsland();
            };

            _timelinePoller.Interval = TimeSpan.FromMilliseconds(250);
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


        private void ConfigureAndShowCeilingMenu()
        {
            bool mediaActive = _segmentNameToModule.TryGetValue("Media", out var mediaModule) && mediaModule.IsActive;
            if (!mediaActive)
            {
                _currentState = IslandState.Hidden;
                ExecuteNotchRestore();
                return;
            }

            _currentState = IslandState.CeilingPeekMenu;
            ExecuteNotchRetract(instantly: true);

            SegmentPower.Visibility = Visibility.Collapsed;
            MenuDivider.Visibility = Visibility.Collapsed;
            SegmentMedia.Visibility = Visibility.Visible;

            double targetMenuWidth = 50;
            CeilingSplitMenu.Width = targetMenuWidth;
            SetWindowSizeAndCenter(targetMenuWidth, 36);
            CeilingSplitMenu.Visibility = Visibility.Visible;
            AnimateCeilingMenuTransform(0, true);
        }

        private void CollapseCeilingMenu(bool restoreNotch = true)
        {
            _selectionDwellTimer?.Stop();
            _ceilingMouseLeaveTimer?.Stop();
            _targetedSegment = "";

            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseInOut };
            DoubleAnimation menuCollapse = new DoubleAnimation(CeilingTranslation.Y, -45, TimeSpan.FromMilliseconds(300)) { EasingFunction = curve };

            menuCollapse.Completed += (ev, args) =>
            {
                CeilingSplitMenu.Visibility = Visibility.Collapsed;
                _currentState = IslandState.Hidden;
                if (restoreNotch)
                {
                    ExecuteNotchRestore();
                    SetWindowSizeAndCenter(37, 18);
                }
            };
            CeilingTranslation.BeginAnimation(TranslateTransform.YProperty, menuCollapse);
        }

        private void CollapseActiveIsland()
        {
            _screenVisibilityCountdown.Stop();
            _timelinePoller.Stop();
            _currentState = IslandState.Hidden;
            int collapseVersion = ++_islandStateVersion;

            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            TimeSpan duration = TimeSpan.FromMilliseconds(500);

            DoubleAnimation squeezeX = new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease };
            DoubleAnimation squeezeY = new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease };

            squeezeY.Completed += (snd, args) =>
            {
                if (collapseVersion != _islandStateVersion) return;

                BatteryView.Visibility = Visibility.Collapsed;
                MediaView.Visibility = Visibility.Collapsed;
                WhatsAppView.Visibility = Visibility.Collapsed;
                IdleStatusView.Visibility = Visibility.Collapsed;
                MediaView.ForceCapsuleCollapse();
                WhatsAppView.ResetToPillState();

                CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                CapsuleScale.ScaleX = 1.0;
                CapsuleScale.ScaleY = 1.0;

                CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, null);
                CapsuleTranslation.Y = -65;

                IslandCapsule.BeginAnimation(UIElement.OpacityProperty, null);
                IslandCapsule.Opacity = 1.0;

                StopAmbientSweep();
                UpdatePageIndicator(0, 0);
                AnimateIslandTransform(-65, 35, 35);
                ExecuteNotchRestore();
                SetWindowSizeAndCenter(37, 18);

                if (_deferMediaTrigger)
                {
                    _deferMediaTrigger = false;
                    ExecuteNotchRetract(instantly: true);
                    MediaView.Visibility = Visibility.Visible;
                    TriggerIslandEngagement(_deferredMediaWidth, 54, 6000);
                }
            };

            CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, squeezeX);
            CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, squeezeY);
        }

        private void CeilingSplitMenu_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _ceilingMouseLeaveTimer.Stop();
        }

        private void CeilingSplitMenu_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _ceilingMouseLeaveTimer.Stop();
            _ceilingMouseLeaveTimer.Start();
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

            var scaleMedia = SegmentMedia.RenderTransform as ScaleTransform;
            if (scaleMedia != null)
            {
                DoubleAnimation scaleAnim = new DoubleAnimation(1.0, 1.15, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                scaleMedia.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                scaleMedia.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            }

            _selectionDwellTimer.Stop(); _selectionDwellTimer.Start();
        }

        private void SegmentGeneric_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            var scaleMedia = SegmentMedia.RenderTransform as ScaleTransform;
            if (scaleMedia != null)
            {
                DoubleAnimation scaleAnim = new DoubleAnimation(scaleMedia.ScaleX, 1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                scaleMedia.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                scaleMedia.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            }

            _selectionDwellTimer.Stop();
            _targetedSegment = "";
        }

        private void ExecuteSegmentSelection()
        {
            string selectionToLaunch = _targetedSegment;
            _targetedSegment = "";
            _currentState = IslandState.Hidden;
            CollapseCeilingMenu(restoreNotch: false);

            var delayTrigger = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            delayTrigger.Tick += (s, e) => {
                delayTrigger.Stop();

                if (_segmentNameToModule.TryGetValue(selectionToLaunch, out var module))
                {
                    int lifespanMs = module.Name.Equals("Media", StringComparison.OrdinalIgnoreCase) ? 7000 : 5000;

                    _timelinePoller.Stop();

                    ActivateModule(module, lifespanMs);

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
                _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(2000);
                _screenVisibilityCountdown.Start();
            }
        }

        private void PermanentNotch_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_currentState == IslandState.Hidden)
                _notchHoverDwellTimer.Start();
        }

        private void PermanentNotch_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _notchHoverDwellTimer.Stop();
        }

        private void AnimateCeilingMenuTransform(double targetY, bool open)
        {
            CubicEase softEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation anim = new DoubleAnimation(CeilingTranslation.Y, targetY, TimeSpan.FromMilliseconds(300)) { EasingFunction = softEase };
            if (open)
            {
                anim.Completed += (s, e) =>
                {
                    if (!CeilingSplitMenu.IsMouseOver)
                    {
                        _ceilingMouseLeaveTimer.Stop();
                        _ceilingMouseLeaveTimer.Start();
                    }
                };
            }
            else
            {
                anim.Completed += (s, e) => { if (_currentState != IslandState.CeilingPeekMenu) CeilingSplitMenu.Visibility = Visibility.Collapsed; };
            }
            CeilingTranslation.BeginAnimation(TranslateTransform.YProperty, anim);
        }

        private void ExecuteNotchRetract(bool instantly)
        {
            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation retract = new DoubleAnimation(NotchTranslation.Y, -25, instantly ? TimeSpan.Zero : TimeSpan.FromMilliseconds(120)) { EasingFunction = curve };
            if (instantly)
            {
                PermanentNotch.Visibility = Visibility.Collapsed;
            }
            else
            {
                retract.Completed += (s, e) => {
                    if (_currentState != IslandState.Hidden)
                        PermanentNotch.Visibility = Visibility.Collapsed;
                };
            }
            NotchTranslation.BeginAnimation(TranslateTransform.YProperty, retract);
        }

        private void ExecuteNotchRestore()
        {
            if (_currentState != IslandState.Hidden) return;
            PermanentNotch.Visibility = Visibility.Visible;
            CubicEase curve = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation restore = new DoubleAnimation(NotchTranslation.Y, 0, TimeSpan.FromMilliseconds(400)) { EasingFunction = curve };
            NotchTranslation.BeginAnimation(TranslateTransform.YProperty, restore);
        }

        public void TriggerIslandEngagement(double targetWidth, double targetHeight, int activeLifespanMs)
        {
            _islandStateVersion++;
            bool wasHidden = (_currentState == IslandState.Hidden);
            _currentState = IslandState.ActivePill;
            ExecuteNotchRetract(instantly: true);

            double windowWidth = Math.Max(37, targetWidth + 24);
            double windowHeight = targetHeight + 18;

            if (wasHidden)
            {
                SetWindowSizeAndCenter(windowWidth, windowHeight);
                IslandCapsule.BeginAnimation(Border.WidthProperty, null);
                IslandCapsule.BeginAnimation(Border.HeightProperty, null);
                IslandCapsule.Width = targetWidth;
                IslandCapsule.Height = targetHeight;

                var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
                CapsuleTranslation.BeginAnimation(TranslateTransform.YProperty, null);
                CapsuleTranslation.Y = 0;
                TimeSpan enterDuration = TimeSpan.FromMilliseconds(420);
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.0, 1.0, enterDuration) { EasingFunction = easeOut });
                CapsuleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.0, 1.0, enterDuration) { EasingFunction = easeOut });
            }
            else
            {
                AnimateWindowBounds(windowWidth, windowHeight, TimeSpan.FromMilliseconds(260));
                AnimateIslandTransform(0, targetWidth, targetHeight);
            }

            StartAmbientSweep();
            _screenVisibilityCountdown.Stop(); _screenVisibilityCountdown.Interval = TimeSpan.FromMilliseconds(activeLifespanMs); _screenVisibilityCountdown.Start();
        }

        private void AnimateIslandTransform(double targetY, double targetWidth, double targetHeight)
        {
            CubicEase liquidDropletEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan duration = TimeSpan.FromMilliseconds(300);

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

        private void StartAmbientSweep()
        {
            AmbientGlowLayer.Visibility = Visibility.Visible;
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

            // Non-matching durations create an organic, non-repeating aurora drift
            AuroraSkyTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-0.35, 0.32, TimeSpan.FromSeconds(4.7)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            AuroraSkyTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-0.22, 0.25, TimeSpan.FromSeconds(6.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            AuroraSkyScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.85, 1.30, TimeSpan.FromSeconds(5.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });

            AuroraNavyTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0.35, -0.30, TimeSpan.FromSeconds(5.9)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            AuroraNavyTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.25, -0.20, TimeSpan.FromSeconds(4.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            AuroraNavyScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, 1.35, TimeSpan.FromSeconds(7.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        }

        private void StopAmbientSweep()
        {
            AuroraSkyTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            AuroraSkyTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            AuroraSkyScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            AuroraNavyTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            AuroraNavyTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            AuroraNavyScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            AmbientGlowLayer.Visibility = Visibility.Collapsed;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE)
            {
                // Allow activation only when clicking the WhatsApp reply TextBox so the user can type
                if (WhatsAppView.Visibility == Visibility.Visible &&
                    WhatsAppView.IsDetailedModeActive &&
                    WhatsAppView.TxtReplyInput.IsMouseOver)
                {
                    return IntPtr.Zero;
                }

                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            }
            return IntPtr.Zero;
        }

        private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
        {
            SetWindowSizeAndCenter(this.Width, this.Height);
        }

        private void SetWindowSizeAndCenter(double width, double height)
        {
            AnimateWindowBounds(width, height, TimeSpan.Zero);
        }

        private void AnimateWindowBounds(double targetWidth, double targetHeight, TimeSpan duration)
        {
            double currentWidth = double.IsNaN(this.Width) ? this.ActualWidth : this.Width;
            double currentHeight = double.IsNaN(this.Height) ? this.ActualHeight : this.Height;
            if (currentWidth <= 0) currentWidth = 37;
            if (currentHeight <= 0) currentHeight = 18;

            double currentLeft = this.Left;
            double currentTop = this.Top;

            if (double.IsNaN(currentLeft) || double.IsNaN(currentTop))
            {
                double initialLeft = 0;
                double initialTop = 0;
                try
                {
                    var currentScreen = System.Windows.Forms.Screen.PrimaryScreen;
                    if (currentScreen != null)
                    {
                        var workingArea = currentScreen.Bounds;
                        double dpiX = 1.0;
                        var presentationSource = PresentationSource.FromVisual(this);
                        if (presentationSource?.CompositionTarget != null)
                        {
                            dpiX = presentationSource.CompositionTarget.TransformToDevice.M11;
                        }
                        double screenCenterX = workingArea.Left + (workingArea.Width / 2.0);
                        initialLeft = (screenCenterX / dpiX) - (currentWidth / 2.0);
                        initialTop = workingArea.Top / dpiX;
                    }
                }
                catch
                {
                    initialLeft = (SystemParameters.PrimaryScreenWidth / 2.0) - (currentWidth / 2.0);
                    initialTop = 0;
                }

                if (double.IsNaN(currentLeft)) this.Left = initialLeft;
                if (double.IsNaN(currentTop)) this.Top = initialTop;

                currentLeft = this.Left;
                currentTop = this.Top;
            }

            double finalWidth = double.IsNaN(targetWidth) ? currentWidth : targetWidth;
            double finalHeight = double.IsNaN(targetHeight) ? currentHeight : targetHeight;

            double finalLeft = currentLeft;
            double finalTop = currentTop;

            try
            {
                var currentScreen = System.Windows.Forms.Screen.PrimaryScreen;
                if (currentScreen != null)
                {
                    var workingArea = currentScreen.Bounds;
                    double dpiX = 1.0;
                    var presentationSource = PresentationSource.FromVisual(this);
                    if (presentationSource?.CompositionTarget != null)
                    {
                        dpiX = presentationSource.CompositionTarget.TransformToDevice.M11;
                    }
                    double screenCenterX = workingArea.Left + (workingArea.Width / 2.0);
                    finalLeft = (screenCenterX / dpiX) - (finalWidth / 2.0);
                    finalTop = workingArea.Top / dpiX;
                }
            }
            catch
            {
                finalLeft = (SystemParameters.PrimaryScreenWidth / 2.0) - (finalWidth / 2.0);
                finalTop = 0;
            }

            if (duration == TimeSpan.Zero)
            {
                this.BeginAnimation(Window.WidthProperty, null);
                this.BeginAnimation(Window.HeightProperty, null);
                this.BeginAnimation(Window.LeftProperty, null);
                this.BeginAnimation(Window.TopProperty, null);
                this.Width = finalWidth;
                this.Height = finalHeight;
                this.Left = finalLeft;
                this.Top = finalTop;
                return;
            }

            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DoubleAnimation widthAnim = new DoubleAnimation(currentWidth, finalWidth, duration) { EasingFunction = ease };
            DoubleAnimation heightAnim = new DoubleAnimation(currentHeight, finalHeight, duration) { EasingFunction = ease };
            DoubleAnimation leftAnim = new DoubleAnimation(currentLeft, finalLeft, duration) { EasingFunction = ease };
            DoubleAnimation topAnim = new DoubleAnimation(currentTop, finalTop, duration) { EasingFunction = ease };

            this.BeginAnimation(Window.WidthProperty, widthAnim);
            this.BeginAnimation(Window.HeightProperty, heightAnim);
            this.BeginAnimation(Window.LeftProperty, leftAnim);
            this.BeginAnimation(Window.TopProperty, topAnim);
        }


    }
}