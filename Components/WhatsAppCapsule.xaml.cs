using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Winsland
{
    public partial class WhatsAppCapsule : System.Windows.Controls.UserControl, IIslandModule
    {
        public new string Name => "WhatsApp";
        public bool IsActive => _hasUnreadMessage;
        public bool ShouldAlert => _hasUnreadMessage && _isNewAlert;
        public FrameworkElement Visual => this;
        public double MinPillWidth => 280;
        public bool IsDetailedModeActive => WhatsAppPostcardView.Visibility == Visibility.Visible;

        private NotificationMonitor? _monitorReference;
        private WhatsAppMessagePacket? _currentPacket;
        private bool _hasUnreadMessage = false;
        private bool _isNewAlert = false;

        public event Action? ReplySubmitted;

        public WhatsAppCapsule()
        {
            InitializeComponent();
        }

        public void LinkNotificationMonitor(NotificationMonitor monitor)
        {
            _monitorReference = monitor;
        }

        public void UpdateMessage(WhatsAppMessagePacket packet)
        {
            _currentPacket = packet;
            _hasUnreadMessage = !string.IsNullOrWhiteSpace(packet.Sender);
            _isNewAlert = true;

            TxtPillSender.Text = packet.Sender;
            TxtPillPreview.Text = string.IsNullOrWhiteSpace(packet.Message) ? "New message" : packet.Message.Replace("\r", " ").Replace("\n", " ");

            TxtPostcardSender.Text = packet.Sender;
            TxtPostcardMessage.Text = string.IsNullOrWhiteSpace(packet.Message) ? "New WhatsApp message" : packet.Message;
            TxtWhatsAppEdition.Text = packet.IsBeta ? "WHATSAPP BETA" : "WHATSAPP";
            TxtHeaderTiming.Text = packet.Timestamp.ToString("hh:mm tt");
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
                levelColor = System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76);
            }
            else if (clamped <= 20)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x30);
            }
            else if (clamped <= 50)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0xAB, 0x00);
            }
            else
            {
                levelColor = System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8);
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

        public void ApplyInterfaceState(bool showDetailedPostcard)
        {
            if (showDetailedPostcard)
            {
                TxtHeaderTiming.Text = DateTime.Now.ToString("hh:mm tt");
                WhatsAppPillView.Visibility = Visibility.Collapsed;
                WhatsAppPostcardView.Visibility = Visibility.Visible;
            }
            else
            {
                WhatsAppPostcardView.Visibility = Visibility.Collapsed;
                WhatsAppPillView.Visibility = Visibility.Visible;
            }
        }

        public void AlertHandled()
        {
            _isNewAlert = false;
        }

        public void ResetToPillState()
        {
            ApplyInterfaceState(showDetailedPostcard: false);
        }

        public double MeasureDesiredPillWidth()
        {
            ApplyInterfaceState(showDetailedPostcard: false);
            Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Max(MinPillWidth, Math.Min(360, DesiredSize.Width + 24));
        }

        private void TxtReplyInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            TxtReplyPlaceholder.Visibility = string.IsNullOrEmpty(TxtReplyInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TxtReplyInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SubmitReply();
            }
        }

        private void BtnSendReply_Click(object sender, RoutedEventArgs e)
        {
            SubmitReply();
        }

        private void SubmitReply()
        {
            string replyText = TxtReplyInput.Text.Trim();
            if (!string.IsNullOrEmpty(replyText))
            {
                try
                {
                    System.Windows.Clipboard.SetText(replyText);
                }
                catch { }
            }

            if (_currentPacket != null)
            {
                _monitorReference?.DismissNotification(_currentPacket.NotificationId);
                _monitorReference?.OpenWhatsAppApp(_currentPacket.AppUserModelId);
            }
            else
            {
                _monitorReference?.OpenWhatsAppApp();
            }

            TxtReplyInput.Clear();
            _hasUnreadMessage = false;
            ReplySubmitted?.Invoke();
        }
    }
}
