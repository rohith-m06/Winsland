using System;
using System.Threading.Tasks;
using System.IO;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Winsland
{
    public class MediaDataPacket
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public bool IsPlaying { get; set; }
        public System.Windows.Media.Imaging.BitmapImage? Thumbnail { get; set; }
    }

    public class MediaMonitor
    {
        private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;
        private readonly Action<MediaDataPacket> _onMediaChanged;

        public GlobalSystemMediaTransportControlsSession? CurrentSession => _sessionManager?.GetCurrentSession();

        public MediaMonitor(Action<MediaDataPacket> onMediaChanged)
        {
            _onMediaChanged = onMediaChanged;
            InitializeAsync().ConfigureAwait(false);
        }

        private async Task InitializeAsync()
        {
            _sessionManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

            if (_sessionManager != null)
            {
                _sessionManager.CurrentSessionChanged += SessionManager_CurrentSessionChanged;
                SyncActiveSessionProperties();
            }
        }

        private void SessionManager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs a)
        {
            SyncActiveSessionProperties();
        }

        private GlobalSystemMediaTransportControlsSession? _activeSession;

        public void Disconnect()
        {
            UnsubscribeActiveSession();
            if (_sessionManager != null)
            {
                _sessionManager.CurrentSessionChanged -= SessionManager_CurrentSessionChanged;
            }
        }

        private void UnsubscribeActiveSession()
        {
            if (_activeSession != null)
            {
                try
                {
                    _activeSession.PlaybackInfoChanged -= ActiveSession_PlaybackInfoChanged;
                    _activeSession.MediaPropertiesChanged -= ActiveSession_MediaPropertiesChanged;
                }
                catch { }
                _activeSession = null;
            }
        }

        public void SyncActiveSessionProperties()
        {
            try
            {
                var session = _sessionManager?.GetCurrentSession();
                if (session != _activeSession)
                {
                    UnsubscribeActiveSession();
                    _activeSession = session;
                    if (_activeSession != null)
                    {
                        _activeSession.PlaybackInfoChanged += ActiveSession_PlaybackInfoChanged;
                        _activeSession.MediaPropertiesChanged += ActiveSession_MediaPropertiesChanged;
                    }
                }

                if (_activeSession != null)
                {
                    UpdatePacket(_activeSession);
                }
                else
                {
                    _onMediaChanged?.Invoke(new MediaDataPacket { IsPlaying = false, Title = "", Artist = "" });
                }
            }
            catch { }
        }

        private void ActiveSession_PlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
        {
            UpdatePacket(sender);
        }

        private void ActiveSession_MediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        {
            UpdatePacket(sender);
        }

        public TimeSpan GetLivePosition()
        {
            try
            {
                var session = _sessionManager?.GetCurrentSession();
                if (session != null)
                {
                    var timeline = session.GetTimelineProperties();
                    if (timeline != null) return timeline.Position;
                }
            }
            catch { }
            return TimeSpan.Zero;
        }

        private async Task<System.Windows.Media.Imaging.BitmapImage?> LoadThumbnailFromRefAsync(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                using (var stream = await thumbRef.OpenReadAsync())
                {
                    using (var memStream = new System.IO.MemoryStream())
                    {
                        await stream.AsStreamForRead().CopyToAsync(memStream);
                        memStream.Position = 0;

                        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = memStream;
                        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private async void UpdatePacket(GlobalSystemMediaTransportControlsSession sender)
        {
            try
            {
                await Task.Delay(150);
                var playback = sender.GetPlaybackInfo();
                var properties = await sender.TryGetMediaPropertiesAsync();

                if (properties != null && playback != null)
                {
                    System.Windows.Media.Imaging.BitmapImage? thumbnail = null;
                    if (properties.Thumbnail != null)
                    {
                        var decoded = await LoadThumbnailFromRefAsync(properties.Thumbnail);
                        if (decoded != null)
                        {
                            string appIdUpper = sender.SourceAppUserModelId.ToUpper();
                            bool isBrowser = appIdUpper.Contains("CHROME") || appIdUpper.Contains("EDGE");
                            if (isBrowser && decoded.PixelWidth == decoded.PixelHeight)
                            {
                                thumbnail = null;
                            }
                            else
                            {
                                thumbnail = decoded;
                            }
                        }
                    }

                    var packet = new MediaDataPacket
                    {
                        Title = properties.Title,
                        Artist = properties.Artist,
                        IsPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                        Thumbnail = thumbnail
                    };

                    _onMediaChanged?.Invoke(packet);
                }
            }
            catch { }
        }
    }
}
