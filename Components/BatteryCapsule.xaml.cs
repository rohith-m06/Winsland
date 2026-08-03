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

            if (isCharging)
            {
                TxtBatteryStatus.Text = "⚡ Charging";
                BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
            }
            else
            {
                TxtBatteryStatus.Text = _batteryPercentage <= 30 ? "⚠️ Battery Level Low" : "Battery Operating";

                if (_batteryPercentage <= 30)
                {
                    BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x17, 0x44));
                }
            }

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
