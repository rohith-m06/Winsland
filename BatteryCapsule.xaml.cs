using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Winsland
{
    public partial class BatteryCapsule : System.Windows.Controls.UserControl
    {
        public BatteryCapsule()
        {
            InitializeComponent();
        }

        public void UpdatePowerDisplay(bool isCharging, int percentage)
        {
            int cleanPercentage = Math.Max(0, Math.Min(100, percentage));

            TxtBatteryPercentage.Text = $"{cleanPercentage}%";

            if (isCharging)
            {
                TxtBatteryStatus.Text = "⚡ Charging";
                BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
            }
            else
            {
                TxtBatteryStatus.Text = cleanPercentage <= 20 ? "⚠️ Battery Level Low" : "Battery Operating" ;

                if (cleanPercentage <= 20)
                {
                    BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x17, 0x44));
                }
                else if (cleanPercentage <= 50)
                {
                    BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xEA, 0x00));
                }
                else
                {
                    BarBatteryLevel.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xA2, 0xFF));
                }
            }

            double maxWidth = 17.0;
            double targetWidth = (cleanPercentage / 100.0) * maxWidth;

            BarBatteryLevel.Width = cleanPercentage > 0 ? Math.Max(2.0, targetWidth) : 0.0;
        }
    }
}