using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;

namespace Winsland
{
    public partial class MediaCapsule : System.Windows.Controls.UserControl
    {
        public bool IsUserDraggingSlider { get; private set; } = false;
        private MediaMonitor? _monitorReference;

        public MediaCapsule()
        {
            InitializeComponent();
        }

        public void LinkMediaMonitor(MediaMonitor monitor)
        {
            _monitorReference = monitor;
        }

        // Updated details method to pull, unpack, and assign real thumbnail images
        public async void UpdateMediaDetails(string title, string artist, bool isPlaying)
        {
            IslandMediaText.Text = string.IsNullOrEmpty(title) ? "Active Video Stream" : title;
            IslandArtistText.Text = string.IsNullOrEmpty(artist) ? "Unknown Channel Source" : artist;
            BtnPlayPause.Content = isPlaying ? "⏸" : "▶";

            var session = _monitorReference?.CurrentSession;
            if (session != null)
            {
                string appId = session.SourceAppUserModelId.ToUpper();
                if (appId.Contains("CHROME")) TxtPlatformSource.Text = "🌐 GOOGLE CHROME STREAM";
                else if (appId.Contains("SPOTIFY")) TxtPlatformSource.Text = "🎵 SPOTIFY CLIENT AUDIO";
                else if (appId.Contains("VLC")) TxtPlatformSource.Text = "🎬 VLC MEDIA PLAYER";
                else TxtPlatformSource.Text = $"📦 SOURCE: {appId}";

                // NEW: Request a clean read snapshot data packet pull
                try
                {
                    var mediaProps = await session.TryGetMediaPropertiesAsync();
                    if (mediaProps != null && mediaProps.Thumbnail != null)
                    {
                        await LoadThumbnailAsync(mediaProps.Thumbnail);
                    }
                    else
                    {
                        ImgThumbnail.Source = null; // Clear if no graphic exists
                    }
                }
                catch
                {
                    ImgThumbnail.Source = null;
                }
            }
        }

        // NEW ASYNCHRONOUS BITMAP BYTE CONVERTER PIPELINE
        private async Task LoadThumbnailAsync(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                using (IRandomAccessStreamWithContentType stream = await thumbRef.OpenReadAsync())
                {
                    using (MemoryStream memStream = new MemoryStream())
                    {
                        // Copy the WinRT native stream data structure parameters out onto a standard memory buffer loop
                        await stream.AsStreamForRead().CopyToAsync(memStream);
                        memStream.Position = 0;

                        BitmapImage bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = memStream;
                        bitmap.CacheOption = BitmapCacheOption.OnLoad; // Keep bytes cached safe in graphics buffer storage
                        bitmap.EndInit();
                        bitmap.Freeze(); // Freeze context threads to allow multi-window thread access

                        // Assign the generated bitmap directly over the XAML display container image control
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
            MediaTimelineSlider.Value = percentage;
            TxtCurrentTime.Text = FormatTimeSpan(position);
            TxtTotalTime.Text = FormatTimeSpan(endTime);
        }

        private string FormatTimeSpan(TimeSpan ts)
        {
            if (ts.TotalHours >= 1) return ts.ToString(@"h\:mm\:ss");
            return ts.ToString(@"mm\:ss");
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

        private async void BtnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_monitorReference?.CurrentSession != null)
                await _monitorReference.CurrentSession.TryTogglePlayPauseAsync();
        }

        private async void BtnBack10s_Click(object sender, RoutedEventArgs e)
        {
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
            var session = _monitorReference?.CurrentSession;
            if (session != null)
            {
                var timeline = session.GetTimelineProperties();
                TimeSpan newPos = timeline.Position + TimeSpan.FromSeconds(10);
                await session.TryChangePlaybackPositionAsync(newPos > timeline.EndTime ? timeline.EndTime.Ticks : newPos.Ticks);
            }
        }
    }
}