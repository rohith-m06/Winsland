using System;
using System.Windows;

namespace Winsland
{
    public partial class IdleStatusCapsule : System.Windows.Controls.UserControl
    {
        private bool _lastCharging = false;
        private int _lastPercentage = 100;

        public IdleStatusCapsule()
        {
            InitializeComponent();
        }

        public void UpdatePower(bool isCharging, int percentage)
        {
            _lastCharging = isCharging;
            _lastPercentage = Math.Max(0, Math.Min(100, percentage));
            RefreshDisplay();
        }

        public void RefreshDisplay()
        {
            TxtIdleTime.Text = DateTime.Now.ToString("hh:mm tt");
            TxtIdleBattery.Text = $"{_lastPercentage}%";
            IconIdleCharging.Visibility = _lastCharging ? Visibility.Visible : Visibility.Collapsed;

            System.Windows.Media.Color levelColor;
            if (_lastCharging)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76);
            }
            else if (_lastPercentage <= 20)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x30);
            }
            else if (_lastPercentage <= 50)
            {
                levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0xAB, 0x00);
            }
            else
            {
                levelColor = System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8);
            }

            var accentBrush = new System.Windows.Media.SolidColorBrush(levelColor);
            BarIdleBatteryLevel.Background = accentBrush;
            TxtIdleBattery.Foreground = _lastCharging || _lastPercentage <= 20
                ? accentBrush
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));

            double maxWidth = 14.5;
            double targetWidth = (_lastPercentage / 100.0) * maxWidth;
            BarIdleBatteryLevel.Width = _lastPercentage > 0 ? Math.Max(2.0, targetWidth) : 0.0;
        }

        public double MeasureDesiredPillWidth()
        {
            RefreshDisplay();
            Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Max(160, DesiredSize.Width + 24);
        }
    }
}
