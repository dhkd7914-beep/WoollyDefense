using NUnit.Framework;
using WoollyDefense.Data;
using WoollyDefense.Meta;

namespace WoollyDefense.Tests
{
    public sealed class AdDeviceProtectionTests
    {
        [Test]
        public void OnlyRecognizedNonTestDevicesCanRequestProductionAds()
        {
            DB.Load();
            var mode = DB.Rules["AdMobTestMode"];
            var devices = DB.Rules[Ads.TestDeviceRule];
            int oldMode = mode.IntValue;
            string oldDevices = devices.StrValue;
            try
            {
                mode.IntValue = 0;
                devices.StrValue = new string('a', 32) + "," + new string('b', 32);
                Assert.IsTrue(Ads.UseAndroidTestAds(new string('A', 32)));
                Assert.IsTrue(Ads.UseAndroidTestAds(new string('b', 32)));
                Assert.IsTrue(Ads.UseAndroidTestAds(null));
                Assert.IsTrue(Ads.UseAndroidTestAds(""));
                Assert.IsTrue(Ads.UseAndroidTestAds(new string('C', 31)));
                Assert.IsTrue(Ads.UseAndroidTestAds(new string('G', 32)));
                Assert.IsFalse(Ads.UseAndroidTestAds(new string('C', 32)));
                mode.IntValue = 1;
                Assert.IsTrue(Ads.UseAndroidTestAds(new string('C', 32)));
            }
            finally
            {
                mode.IntValue = oldMode;
                devices.StrValue = oldDevices;
            }
        }
    }
}
