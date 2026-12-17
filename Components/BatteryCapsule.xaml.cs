using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Winsland
{
    public partial class BatteryCapsule : System.Windows.Controls.UserControl, IIslandModule
    {
        public new string Name => "Power";
        public bool IsActive => _shouldAlert;
        public bool ShouldAlert => _shouldAlert;
        public FrameworkElement Visual => this;
        public double MinPillWidth => 230;

        private bool _shouldAlert = false;
        private bool _isCharging = false;
        private int _batteryPercentage = 100;

        public BatteryCapsule()
        {
            InitializeComponent();
        }

        public void UpdatePowerDisplay(bool isCharging, int percentage)
        {
            _isCharging = isCharging;
            _batteryPercentage = Math.Max(0, Math.Min(100, percentage));
            _shouldAlert = isCharging || _batteryPercentage <= 30;

            TxtBatteryPercentage.Text = $"{_batteryPercentage}%";

            System.Windows.Media.Color levelColor;
            if (isCharging)
            {
                TxtBatteryStatus.Text = "Charging";
                IconChargingBolt.Visibility = Visibility.Visible;
                IconBatteryAlert.Visibility = Visibility.Collapsed;
                levelColor = System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76); // Emerald Green
            }
            else
            {
                IconChargingBolt.Visibility = Visibility.Collapsed;
                bool isLow = _batteryPercentage <= 20;
                IconBatteryAlert.Visibility = isLow ? Visibility.Visible : Visibility.Collapsed;
                TxtBatteryStatus.Text = _batteryPercentage <= 30 ? "Battery Low" : "On Battery";

                if (isLow)
                {
                    levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x30); // Red
                }
                else if (_batteryPercentage <= 50)
                {
                    levelColor = System.Windows.Media.Color.FromRgb(0xFF, 0xAB, 0x00); // Amber
                }
                else
                {
                    levelColor = System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8); // Sky Blue
                }
            }

            var accentBrush = new System.Windows.Media.SolidColorBrush(levelColor);
            BarBatteryLevel.Background = accentBrush;
            TxtBatteryPercentage.Foreground = isCharging || _batteryPercentage <= 20
                ? accentBrush
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));

            double maxWidth = 17.0;
            double targetWidth = (_batteryPercentage / 100.0) * maxWidth;

            BarBatteryLevel.Width = _batteryPercentage > 0 ? Math.Max(2.0, targetWidth) : 0.0;
        }

        public void AlertHandled() { }
        public void ResetToPillState() { }

        public double MeasureDesiredPillWidth()
        {
            Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Max(MinPillWidth, DesiredSize.Width + 32);
        }
    }
}
