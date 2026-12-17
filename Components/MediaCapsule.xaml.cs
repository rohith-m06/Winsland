using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;

namespace Winsland
{
    public partial class MediaCapsule : System.Windows.Controls.UserControl, IIslandModule
    {
        public bool IsUserDraggingSlider { get; private set; } = false;
        public new string Name => "Media";
        public bool IsActive => _hasActiveMediaSession;
        public bool ShouldAlert => _hasActiveMediaSession && _trackChanged;
        public FrameworkElement Visual => this;
        public double MinPillWidth => 280;

        private MediaMonitor? _monitorReference;
        private DoubleAnimation? _marqueeAnimation;
        private string _renderedMarqueeText = "";
        private bool _isMarqueeRunning = false;
        private bool _hasActiveMediaSession = false;
        private bool _trackChanged = false;
        private string _lastLoadedThumbnailTitle = "";

        private static readonly System.Collections.Generic.Dictionary<string, BitmapImage> _artworkCache = new();
        private static readonly System.Collections.Generic.List<string> _artworkKeysOrder = new();
        private const int MaxCacheSize = 20;

        private static readonly System.Collections.Generic.Dictionary<string, string> _appIconTextCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly System.Collections.Generic.Dictionary<string, System.Windows.Media.ImageSource> _extractedIconCache = new(StringComparer.OrdinalIgnoreCase);

        private System.Windows.Media.ImageSource? GetAppIcon(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return null;

            lock (_extractedIconCache)
            {
                if (_extractedIconCache.TryGetValue(appId, out var cachedIcon))
                {
                    return cachedIcon;
                }
            }

            try
            {
                string candidateName = appId;
                int lastExclamation = appId.LastIndexOf('!');
                if (lastExclamation >= 0)
                {
                    candidateName = appId.Substring(lastExclamation + 1);
                }
                else
                {
                    int lastDot = appId.LastIndexOf('.');
                    if (lastDot >= 0)
                    {
                        candidateName = appId.Substring(lastDot + 1);
                    }
                }

                int lastDotPart = candidateName.LastIndexOf('.');
                if (lastDotPart >= 0)
                {
                    candidateName = candidateName.Substring(lastDotPart + 1);
                }

                candidateName = candidateName.Trim();

                var processes = System.Diagnostics.Process.GetProcesses();
                System.Diagnostics.Process? matchingProcess = null;
                foreach (var p in processes)
                {
                    try
                    {
                        if (p.ProcessName.Equals(candidateName, System.StringComparison.OrdinalIgnoreCase) ||
                            appId.Contains(p.ProcessName, System.StringComparison.OrdinalIgnoreCase) ||
                            p.ProcessName.Contains(candidateName, System.StringComparison.OrdinalIgnoreCase))
                        {
                            matchingProcess = p;
                            break;
                        }
                    }
                    catch { }
                }

                if (matchingProcess != null)
                {
                    string exePath = matchingProcess.MainModule?.FileName ?? "";
                    if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    {
                        using (var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                        {
                            if (sysIcon != null)
                            {
                                var imageSource = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                                    sysIcon.Handle,
                                    System.Windows.Int32Rect.Empty,
                                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                                imageSource.Freeze();

                                lock (_extractedIconCache)
                                {
                                    _extractedIconCache[appId] = imageSource;
                                }
                                return imageSource;
                            }
                        }
                    }
                }
            }
            catch { }

            try
            {
                string localFile = "";
                if (appId.Contains("chrome", System.StringComparison.OrdinalIgnoreCase))
                {
                    localFile = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "chrome_logo.png");
                    if (!File.Exists(localFile)) localFile = "chrome_logo.png";
                }
                else if (appId.Contains("spotify", System.StringComparison.OrdinalIgnoreCase))
                {
                    localFile = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "spotify_logo.png");
                    if (!File.Exists(localFile)) localFile = "spotify_logo.png";
                }

                if (!string.IsNullOrEmpty(localFile) && File.Exists(localFile))
                {
                    BitmapImage bitmap = new BitmapImage(new Uri(localFile, UriKind.RelativeOrAbsolute));
                    bitmap.Freeze();
                    lock (_extractedIconCache)
                    {
                        _extractedIconCache[appId] = bitmap;
                    }
                    return bitmap;
                }
            }
            catch { }

            return null;
        }

        private static void AddToCache(string key, BitmapImage bitmap)
        {
            lock (_artworkCache)
            {
                if (_artworkCache.ContainsKey(key))
                {
                    _artworkKeysOrder.Remove(key);
                    _artworkKeysOrder.Add(key);
                    return;
                }

                if (_artworkCache.Count >= MaxCacheSize)
                {
                    string oldestKey = _artworkKeysOrder[0];
                    _artworkKeysOrder.RemoveAt(0);
                    _artworkCache.Remove(oldestKey);
                }

                _artworkCache[key] = bitmap;
                _artworkKeysOrder.Add(key);
            }
        }

        public bool IsDetailedModeActive => FullPostcardView.Visibility == Visibility.Visible;

        public MediaCapsule()
        {
            InitializeComponent();
            this.SizeChanged += (s, e) => ResetMarqueeAnimation(forceRestart: false);
            this.IsVisibleChanged += (s, e) =>
            {
                if (!(bool)e.NewValue)
                {
                    ForceCapsuleCollapse();
                }
            };
        }

        public void UpdateHeaderPower(bool isCharging, int percentage)
        {
            int clamped = Math.Max(0, Math.Min(100, percentage));
            TxtHeaderBattery.Text = $"{clamped}%";
            IconHeaderCharging.Visibility = isCharging ? Visibility.Visible : Visibility.Collapsed;
            TxtHeaderTiming.Text = DateTime.Now.ToString("hh:mm tt");

            System.Windows.Media.Color levelColor;
            if (isCharging)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76); // Emerald Green
            }
            else if (clamped <= 20)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x30); // Red
            }
            else if (clamped <= 50)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0xAB, 0x00); // Amber
            }
            else
            {
                levelColor = System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8); // Sky Blue
            }

            var accentBrush = new System.Windows.Media.SolidColorBrush(levelColor);
            BarHeaderBatteryLevel.Background = accentBrush;
            TxtHeaderBattery.Foreground = isCharging || clamped <= 20
                ? accentBrush
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));

            double maxWidth = 14.5;
            double targetWidth = (clamped / 100.0) * maxWidth;
            BarHeaderBatteryLevel.Width = clamped > 0 ? Math.Max(2.0, targetWidth) : 0.0;
        }

        public void LinkMediaMonitor(MediaMonitor monitor)
        {
            _monitorReference = monitor;
        }

        public void SetActiveSessionState(bool hasSession)
        {
            _hasActiveMediaSession = hasSession;
        }

        public void ForceCapsuleCollapse()
        {
            TxtPillTitle.BeginAnimation(Canvas.LeftProperty, null);
            _isMarqueeRunning = false;
            _renderedMarqueeText = "";

            this.BeginAnimation(System.Windows.Controls.UserControl.WidthProperty, null);
            this.BeginAnimation(System.Windows.Controls.UserControl.HeightProperty, null);
            this.Width = double.NaN;
            this.Height = double.NaN;

            MasterMediaGrid.BeginAnimation(Grid.WidthProperty, null);
            MasterMediaGrid.BeginAnimation(Grid.HeightProperty, null);
            MasterMediaGrid.Width = double.NaN;
            MasterMediaGrid.Height = double.NaN;
        }

        public void UpdateMediaDetails(string title, string artist, bool isPlaying, BitmapImage? thumbnail)
        {
            string finalTitle = string.IsNullOrEmpty(title) ? (_hasActiveMediaSession ? "Active Video Stream" : "No Active Stream") : title;
            string finalArtist = string.IsNullOrEmpty(artist) ? (_hasActiveMediaSession ? "Unknown Channel" : "Idle") : artist;
            string playToken = isPlaying ? "⏸" : "▶";

            string upperTitle = finalTitle.ToUpper();
            if (upperTitle.StartsWith("AD ") || upperTitle.Contains("ADVERTISEMENT") || finalTitle == "Advertisement")
            {
                return;
            }

            IslandMediaText.Text = finalTitle;
            IslandArtistText.Text = finalArtist;
            BtnPostcardPlayPause.Content = playToken;
            BtnPillPlayPause.Content = playToken;

            string targetMarqueeString = string.IsNullOrEmpty(artist) ? finalTitle : $"{finalTitle}  •  {finalArtist}";

            if (_renderedMarqueeText != targetMarqueeString)
            {
                _renderedMarqueeText = targetMarqueeString;
                TxtPillTitle.Text = _renderedMarqueeText;
                ResetMarqueeAnimation(forceRestart: true);
            }

            var session = _monitorReference?.CurrentSession;
            if (session != null)
            {
                string appId = session.SourceAppUserModelId;
                string platformText;
                lock (_appIconTextCache)
                {
                    if (!_appIconTextCache.TryGetValue(appId, out platformText!))
                    {
                        string appIdUpper = appId.ToUpper();
                        if (appIdUpper.Contains("CHROME")) platformText = "GOOGLE CHROME STREAM";
                        else if (appIdUpper.Contains("SPOTIFY")) platformText = "SPOTIFY CLIENT AUDIO";
                        else platformText = $"SOURCE: {appIdUpper}";
                        _appIconTextCache[appId] = platformText;
                    }
                }
                TxtPlatformSource.Text = platformText;

                var appIcon = GetAppIcon(appId);
                if (appIcon != null)
                {
                    ImgAppLogo.Source = appIcon;
                    ImgAppLogo.Visibility = Visibility.Visible;
                    ImgPillAppLogo.Source = appIcon;
                    ImgPillAppLogo.Visibility = Visibility.Visible;
                }
                else
                {
                    ImgAppLogo.Source = null;
                    ImgAppLogo.Visibility = Visibility.Collapsed;
                    ImgPillAppLogo.Source = null;
                    ImgPillAppLogo.Visibility = Visibility.Collapsed;
                }

                string cacheKey = finalTitle.Trim().ToLower();

                if (thumbnail != null)
                {
                    _lastLoadedThumbnailTitle = finalTitle;
                    AddToCache(cacheKey, thumbnail);
                    ImgThumbnail.Source = thumbnail;
                }
                else
                {
                    bool skipClear = (_lastLoadedThumbnailTitle == finalTitle && ImgThumbnail.Source != null);
                    if (!skipClear)
                    {
                        _lastLoadedThumbnailTitle = finalTitle;
                        lock (_artworkCache)
                        {
                            if (_artworkCache.TryGetValue(cacheKey, out var cachedBitmap))
                            {
                                ImgThumbnail.Source = cachedBitmap;
                            }
                            else
                            {
                                ImgThumbnail.Source = null;
                            }
                        }
                    }
                }
            }
            else
            {
                TxtPlatformSource.Text = "SYSTEM AUDIO STREAM";
                ImgAppLogo.Source = null;
                ImgAppLogo.Visibility = Visibility.Collapsed;
                ImgPillAppLogo.Source = null;
                ImgPillAppLogo.Visibility = Visibility.Collapsed;
            }
        }

        private void ResetMarqueeAnimation(bool forceRestart)
        {
            if (!forceRestart && _isMarqueeRunning)
            {
                return;
            }

            TxtPillTitle.BeginAnimation(Canvas.LeftProperty, null);
            _isMarqueeRunning = false;
            this.UpdateLayout();

            double canvasWidth = MarqueeCanvas.ActualWidth;
            double textWidth = TxtPillTitle.ActualWidth;

            if (this.Visibility != Visibility.Visible || FullPostcardView.Visibility == Visibility.Visible)
            {
                return;
            }

            if (textWidth > canvasWidth && canvasWidth > 0)
            {
                _marqueeAnimation = new DoubleAnimation
                {
                    From = 15,
                    To = -(textWidth + 10),
                    Duration = TimeSpan.FromSeconds(14),
                    AutoReverse = false,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                TxtPillTitle.BeginAnimation(Canvas.LeftProperty, _marqueeAnimation);
                _isMarqueeRunning = true;
            }
            else
            {
                Canvas.SetLeft(TxtPillTitle, 0);
            }
        }



        public void ApplyInterfaceState(bool showDetailedPostcard, bool instant = false)
        {
            if (showDetailedPostcard)
            {
                TxtHeaderTiming.Text = DateTime.Now.ToString("hh:mm tt");
            }

            if (instant)
            {
                this.BeginAnimation(System.Windows.Controls.UserControl.WidthProperty, null);
                this.BeginAnimation(System.Windows.Controls.UserControl.HeightProperty, null);
                MasterMediaGrid.BeginAnimation(Grid.WidthProperty, null);
                MasterMediaGrid.BeginAnimation(Grid.HeightProperty, null);
                this.Width = double.NaN;
                this.Height = double.NaN;
                MasterMediaGrid.Width = double.NaN;
                MasterMediaGrid.Height = double.NaN;

                SleekPillView.BeginAnimation(UIElement.OpacityProperty, null);
                FullPostcardView.BeginAnimation(UIElement.OpacityProperty, null);
                SleekPillView.Opacity = 1.0;
                FullPostcardView.Opacity = 1.0;
                SleekPillView.Visibility = showDetailedPostcard ? Visibility.Collapsed : Visibility.Visible;
                FullPostcardView.Visibility = showDetailedPostcard ? Visibility.Visible : Visibility.Collapsed;
                ResetMarqueeAnimation(forceRestart: true);
                return;
            }

            TimeSpan duration = TimeSpan.FromMilliseconds(550);
            TimeSpan fadeDuration = TimeSpan.FromMilliseconds(300);

            double targetWidth = showDetailedPostcard ? 360 : MeasureDesiredPillWidth();
            double targetHeight = showDetailedPostcard ? 170 : 54;

            DoubleAnimation widthAnim = new DoubleAnimation(this.Width > 0 && !double.IsNaN(this.Width) ? this.Width : (showDetailedPostcard ? 260 : 160), targetWidth, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            DoubleAnimation heightAnim = new DoubleAnimation(this.Height > 0 && !double.IsNaN(this.Height) ? this.Height : (showDetailedPostcard ? 170 : 54), targetHeight, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            this.BeginAnimation(System.Windows.Controls.UserControl.WidthProperty, widthAnim);
            this.BeginAnimation(System.Windows.Controls.UserControl.HeightProperty, heightAnim);
            MasterMediaGrid.BeginAnimation(Grid.WidthProperty, widthAnim);
            MasterMediaGrid.BeginAnimation(Grid.HeightProperty, heightAnim);

            DoubleAnimation fadeOut = new DoubleAnimation(1.0, 0.0, fadeDuration);
            DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, fadeDuration);

            if (showDetailedPostcard)
            {
                SleekPillView.Visibility = Visibility.Visible;
                FullPostcardView.Visibility = Visibility.Visible;
                FullPostcardView.Opacity = 0.0;

                fadeOut.Completed += (s, e) =>
                {
                    SleekPillView.Visibility = Visibility.Collapsed;
                    SleekPillView.Opacity = 1.0;
                };

                SleekPillView.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                FullPostcardView.BeginAnimation(UIElement.OpacityProperty, fadeIn);

                ResetMarqueeAnimation(forceRestart: true);
            }
            else
            {
                SleekPillView.Visibility = Visibility.Visible;
                FullPostcardView.Visibility = Visibility.Visible;
                SleekPillView.Opacity = 0.0;

                fadeOut.Completed += (s, e) =>
                {
                    FullPostcardView.Visibility = Visibility.Collapsed;
                    FullPostcardView.Opacity = 1.0;
                };

                FullPostcardView.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                SleekPillView.BeginAnimation(UIElement.OpacityProperty, fadeIn);

                ResetMarqueeAnimation(forceRestart: true);
            }
        }

        public void AlertHandled()
        {
            _trackChanged = false;
        }

        public void ResetToPillState()
        {
            ApplyInterfaceState(showDetailedPostcard: false);
        }

        public double MeasureDesiredPillWidth()
        {
            return 280;
        }

        private void MasterMediaGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsDetailedModeActive)
            {
                if (e.OriginalSource is DependencyObject depObj)
                {
                    var parent = depObj;
                    while (parent != null && parent != MasterMediaGrid)
                    {
                        if (parent is System.Windows.Controls.Primitives.ButtonBase)
                        {
                            return;
                        }
                        parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
                    }
                }

                if (Window.GetWindow(this) is MainWindow mainWin)
                {
                    mainWin.ExecutePillToPostcardMorph();
                }
            }
        }

        private async void BtnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                if (_monitorReference?.CurrentSession != null)
                {
                    await _monitorReference.CurrentSession.TryTogglePlayPauseAsync();
                }
            }
            catch { }
        }

        private async void BtnBack10s_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                var session = _monitorReference?.CurrentSession;
                if (session != null)
                {
                    var timeline = session.GetTimelineProperties();
                    TimeSpan newPos = timeline.Position - TimeSpan.FromSeconds(10);
                    await session.TryChangePlaybackPositionAsync(newPos.TotalSeconds < 0 ? 0 : newPos.Ticks);
                }
            }
            catch { }
        }

        private async void BtnForward10s_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            try
            {
                var session = _monitorReference?.CurrentSession;
                if (session != null)
                {
                    var timeline = session.GetTimelineProperties();
                    TimeSpan newPos = timeline.Position + TimeSpan.FromSeconds(10);
                    await session.TryChangePlaybackPositionAsync(newPos > timeline.EndTime ? timeline.EndTime.Ticks : newPos.Ticks);
                }
            }
            catch { }
        }

        private async void Slider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            var slider = sender as Slider;
            if (slider == null || _monitorReference?.CurrentSession == null) return;

            System.Windows.Point pt = e.GetPosition(slider);
            double ratio = pt.X / slider.ActualWidth;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;

            double targetValue = ratio * (slider.Maximum - slider.Minimum) + slider.Minimum;
            slider.Value = targetValue;

            var timeline = _monitorReference.CurrentSession.GetTimelineProperties();
            if (timeline != null && timeline.EndTime.TotalSeconds > 0)
            {
                double targetSeconds = (targetValue / 100.0) * timeline.EndTime.TotalSeconds;
                await _monitorReference.CurrentSession.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(targetSeconds).Ticks);
            }
        }

        private void Slider_DragStarted(object sender, DragStartedEventArgs e) => IsUserDraggingSlider = true;

        private async void Slider_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (_monitorReference?.CurrentSession != null)
            {
                var timeline = _monitorReference.CurrentSession.GetTimelineProperties();
                if (timeline != null && timeline.EndTime.TotalSeconds > 0)
                {
                    double targetSeconds = (MediaTimelineSlider.Value / 100.0) * timeline.EndTime.TotalSeconds;
                    await _monitorReference.CurrentSession.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(targetSeconds).Ticks);
                }
            }
            IsUserDraggingSlider = false;
        }

        public void UpdateTimelineUI(TimeSpan position, TimeSpan endTime, double percentage)
        {
            if (IsUserDraggingSlider || !IsDetailedModeActive) return;
            bool isLive = endTime.TotalSeconds <= 0;
            MediaTimelineSlider.IsEnabled = !isLive;
            MediaTimelineSlider.Value = isLive ? 100 : percentage;
            TxtCurrentTime.Text = FormatTimeSpan(position);
            TxtTotalTime.Text = isLive ? "LIVE" : FormatTimeSpan(endTime);
            TxtHeaderTiming.Text = DateTime.Now.ToString("hh:mm tt");
        }

        private string FormatTimeSpan(TimeSpan ts)
        {
            if (ts.TotalHours >= 1) return ts.ToString(@"h\:mm\:ss");
            return ts.ToString(@"mm\:ss");
        }
    }
}
