using System;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Winsland
{
    public class MediaDataPacket
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public bool IsPlaying { get; set; }
        // NEW: Property to hold the raw system thumbnail stream pointer
        public IRandomAccessStreamReference? ThumbnailReference { get; set; }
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

        public void SyncActiveSessionProperties()
        {
            var session = _sessionManager?.GetCurrentSession();
            if (session != null)
            {
                session.PlaybackInfoChanged += (s, e) => UpdatePacket(s);
                session.MediaPropertiesChanged += (s, e) => UpdatePacket(s);
                UpdatePacket(session);
            }
        }

        public TimeSpan GetLivePosition()
        {
            var session = _sessionManager?.GetCurrentSession();
            if (session != null)
            {
                var timeline = session.GetTimelineProperties();
                if (timeline != null) return timeline.Position;
            }
            return TimeSpan.Zero;
        }

        private async void UpdatePacket(GlobalSystemMediaTransportControlsSession sender)
        {
            try
            {
                var playback = sender.GetPlaybackInfo();
                var properties = await sender.TryGetMediaPropertiesAsync();

                if (properties != null && playback != null)
                {
                    var packet = new MediaDataPacket
                    {
                        Title = properties.Title,
                        Artist = properties.Artist,
                        IsPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                        // NEW: Capturing the thumbnail reference directly from the OS media framework properties
                        ThumbnailReference = properties.Thumbnail
                    };

                    _onMediaChanged?.Invoke(packet);
                }
            }
            catch { }
        }
    }
}