using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;

namespace Winsland
{
    public partial class MediaCapsule : System.Windows.Controls.UserControl
    {
        public bool IsUserDraggingSlider { get; private set; } = false;
        private MediaMonitor? _monitorReference;
        private DoubleAnimation? _marqueeAnimation;
        private string _renderedMarqueeText = "";
        private bool _isMarqueeRunning = false;

        public bool IsDetailedModeActive => FullPostcardView.Visibility == Visibility.Visible;

        public MediaCapsule()
        {
            InitializeComponent();
            this.SizeChanged += (s, e) => ResetMarqueeAnimation(forceRestart: false);
        }

        public void LinkMediaMonitor(MediaMonitor monitor)
        {
            _monitorReference = monitor;
        }

        public void ForceCapsuleCollapse()
        {
            TxtPillTitle.BeginAnimation(Canvas.LeftProperty, null);
            _isMarqueeRunning = false;
            _renderedMarqueeText = "";
        }

        public async void UpdateMediaDetails(string title, string artist, bool isPlaying)
        {
            string finalTitle = string.IsNullOrEmpty(title) ? "Active Video Stream" : title;
            string finalArtist = string.IsNullOrEmpty(artist) ? "Unknown Channel" : artist;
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
                string appId = session.SourceAppUserModelId.ToUpper();
                if (appId.Contains("CHROME")) TxtPlatformSource.Text = "🌐 GOOGLE CHROME STREAM";
                else if (appId.Contains("SPOTIFY")) TxtPlatformSource.Text = "🎵 SPOTIFY CLIENT AUDIO";
                else TxtPlatformSource.Text = $"📦 SOURCE: {appId}";

                try
                {
                    var mediaProps = await session.TryGetMediaPropertiesAsync();
                    if (mediaProps != null && mediaProps.Thumbnail != null)
                    {
                        await LoadThumbnailAsync(mediaProps.Thumbnail);
                    }
                    else
                    {
                        ImgThumbnail.Source = null;
                    }
                }
                catch
                {
                    ImgThumbnail.Source = null;
                }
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

        private async Task LoadThumbnailAsync(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                using (IRandomAccessStreamWithContentType stream = await thumbRef.OpenReadAsync())
                {
                    using (MemoryStream memStream = new MemoryStream())
                    {
                        await stream.AsStreamForRead().CopyToAsync(memStream);
                        memStream.Position = 0;

                        BitmapImage bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = memStream;
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        bitmap.Freeze();

                        ImgThumbnail.Source = bitmap;
                    }
                }
            }
            catch
            {
                ImgThumbnail.Source = null;
            }
        }

        public void UpdateTimelineUI(TimeSpan position, TimeSpan endTime, double percentage)
        {
            if (IsUserDraggingSlider || !IsDetailedModeActive) return;
            MediaTimelineSlider.Value = percentage;
            TxtCurrentTime.Text = FormatTimeSpan(position);
            TxtTotalTime.Text = FormatTimeSpan(endTime);
        }

        private string FormatTimeSpan(TimeSpan ts)
        {
            if (ts.TotalHours >= 1) return ts.ToString(@"h\:mm\:ss");
            return ts.ToString(@"mm\:ss");
        }

        public void ApplyInterfaceState(bool showDetailedPostcard)
        {
            if (showDetailedPostcard)
            {
                SleekPillView.Visibility = Visibility.Collapsed;
                FullPostcardView.Visibility = Visibility.Visible;
                this.Width = 360;
                MasterMediaGrid.Width = 360;
                ResetMarqueeAnimation(forceRestart: true);
            }
            else
            {
                FullPostcardView.Visibility = Visibility.Collapsed;
                SleekPillView.Visibility = Visibility.Visible;
                this.Width = 260;
                MasterMediaGrid.Width = 260;
                ResetMarqueeAnimation(forceRestart: true);
            }
        }

        private void MasterMediaGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsDetailedModeActive)
            {
                if (Window.GetWindow(this) is MainWindow mainWin)
                {
                    mainWin.ExecutePillToPostcardMorph();
                }
            }
        }

        private async void BtnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (_monitorReference?.CurrentSession != null)
                await _monitorReference.CurrentSession.TryTogglePlayPauseAsync();
        }

        private async void BtnBack10s_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var session = _monitorReference?.CurrentSession;
            if (session != null)
            {
                var timeline = session.GetTimelineProperties();
                TimeSpan newPos = timeline.Position - TimeSpan.FromSeconds(10);
                await session.TryChangePlaybackPositionAsync(newPos.TotalSeconds < 0 ? 0 : newPos.Ticks);
            }
        }

        private async void BtnForward10s_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var session = _monitorReference?.CurrentSession;
            if (session != null)
            {
                var timeline = session.GetTimelineProperties();
                TimeSpan newPos = timeline.Position + TimeSpan.FromSeconds(10);
                await session.TryChangePlaybackPositionAsync(newPos > timeline.EndTime ? timeline.EndTime.Ticks : newPos.Ticks);
            }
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
    }
}