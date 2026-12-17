using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Winsland
{
    public class WhatsAppMessagePacket
    {
        public uint NotificationId { get; set; }
        public string Sender { get; set; } = "";
        public string Message { get; set; } = "";
        public string AppUserModelId { get; set; } = "";
        public bool IsBeta { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public class NotificationMonitor
    {
        private UserNotificationListener? _listener;
        private readonly Action<WhatsAppMessagePacket> _onMessageReceived;
        private readonly HashSet<uint> _seenIds = new();
        private bool _isListening = false;

        public string? LastDetectedAumid { get; private set; }

        public NotificationMonitor(Action<WhatsAppMessagePacket> onMessageReceived)
        {
            _onMessageReceived = onMessageReceived;
            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            try
            {
                _listener = UserNotificationListener.Current;
                var status = await _listener.RequestAccessAsync();
                if (status != UserNotificationListenerAccessStatus.Allowed)
                {
                    return;
                }

                _isListening = true;
                _listener.NotificationChanged += Listener_NotificationChanged;

                // Seed existing WhatsApp notification IDs without popping old alerts
                var existing = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
                foreach (var n in existing)
                {
                    if (IsWhatsAppNotification(n))
                    {
                        _seenIds.Add(n.Id);
                        LastDetectedAumid = n.AppInfo?.AppUserModelId;
                    }
                }
            }
            catch
            {
                // Unpackaged apps without Package Identity cannot access UserNotificationListener
                _isListening = false;
            }
        }

        private async void Listener_NotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
        {
            if (!_isListening || args.ChangeKind != UserNotificationChangedKind.Added) return;

            try
            {
                var notifications = await sender.GetNotificationsAsync(NotificationKinds.Toast);
                var match = notifications.FirstOrDefault(n => n.Id == args.UserNotificationId && IsWhatsAppNotification(n));
                if (match == null || _seenIds.Contains(match.Id)) return;

                _seenIds.Add(match.Id);
                string aumid = match.AppInfo?.AppUserModelId ?? "";
                LastDetectedAumid = aumid;

                var binding = match.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                var texts = binding?.GetTextElements()?.Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                if (texts == null || texts.Count == 0) return;

                string senderName = texts[0];
                string messageBody = texts.Count > 1 ? string.Join("\n", texts.Skip(1)) : "";

                _onMessageReceived?.Invoke(new WhatsAppMessagePacket
                {
                    NotificationId = match.Id,
                    Sender = senderName,
                    Message = messageBody,
                    AppUserModelId = aumid,
                    IsBeta = aumid.Contains("Beta", StringComparison.OrdinalIgnoreCase),
                    Timestamp = DateTime.Now
                });
            }
            catch { }
        }

        private static bool IsWhatsAppNotification(UserNotification notification)
        {
            string aumid = notification?.AppInfo?.AppUserModelId ?? "";
            string display = notification?.AppInfo?.DisplayInfo?.DisplayName ?? "";
            return aumid.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
                   display.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase);
        }

        public void DismissNotification(uint notificationId)
        {
            if (!_isListening || _listener == null || notificationId == 0) return;
            try
            {
                _listener.RemoveNotification(notificationId);
            }
            catch { }
        }

        public void OpenWhatsAppApp(string? preferredAumid = null)
        {
            string? targetAumid = !string.IsNullOrWhiteSpace(preferredAumid) ? preferredAumid : LastDetectedAumid;
            try
            {
                if (!string.IsNullOrWhiteSpace(targetAumid))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"shell:AppsFolder\\{targetAumid}",
                        UseShellExecute = true
                    });
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = "whatsapp://",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        public void Disconnect()
        {
            if (_listener != null && _isListening)
            {
                try
                {
                    _listener.NotificationChanged -= Listener_NotificationChanged;
                }
                catch { }
            }
            _isListening = false;
        }
    }
}
