#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using CityTwin.Calibration;
using CityTwin.Core;

namespace CityTwin.Tests
{
    public class VideoOutTests
    {
        private static readonly MonitorInfo Staff = new MonitorInfo("DELL", 0, 0, 1920, 1080);
        private static readonly MonitorInfo Left = new MonitorInfo("EPSON", -1920, 0, 1920, 1080);
        private static readonly MonitorInfo Right = new MonitorInfo("EPSON", 1920, 0, 1920, 1080);

        private static int Pick(string saved, params MonitorInfo[] monitors) => MonitorInfo.Pick(monitors, saved, Staff.Key);

        [Test]
        public void Pick_OnlyTheStaffScreen_NoMonitor()
        {
            Assert.That(Pick(null, Staff), Is.EqualTo(-1));
            Assert.That(Pick(Staff.Key, Staff), Is.EqualTo(-1), "the picture must never cover the controls");
        }

        [Test]
        public void Pick_NothingSaved_FirstOtherMonitor()
        {
            Assert.That(Pick(null, Staff, Right), Is.EqualTo(1));
            Assert.That(Pick("", Left, Staff), Is.EqualTo(0));
        }

        [Test]
        public void Pick_SavedMonitor_AlsoWhenTheOrderChanges()
        {
            Assert.That(Pick(Right.Key, Left, Staff, Right), Is.EqualTo(2), "identical projectors differ by place");
            Assert.That(Pick(Right.Key, Right, Staff, Left), Is.EqualTo(0));
        }

        [Test]
        public void Pick_SavedMonitorMoved_FoundByName()
        {
            var other = new MonitorInfo("LG", 1920, 0, 2560, 1440);
            var moved = new MonitorInfo("EPSON", 4480, 0, 1920, 1080);
            Assert.That(Pick(Right.Key, Staff, other, moved), Is.EqualTo(2));
            Assert.That(Pick(Right.Key, Staff, other), Is.EqualTo(1), "gone: the other monitor");
        }

        [Test]
        public void Files_RoundTrip()
        {
            var values = VideoOutFiles.Read(VideoOutFiles.Write(("target", Left.Key), ("time", "123"), ("monitor", "")));
            Assert.That(values["target"], Is.EqualTo("EPSON@-1920,0"));
            Assert.That(VideoOutFiles.Number(values, "time"), Is.EqualTo(123));
            Assert.That(VideoOutFiles.Number(values, "missing"), Is.EqualTo(0));
            Assert.That(values["monitor"], Is.Empty);
            Assert.That(VideoOutFiles.Read(null), Is.Empty);
        }

        [Test]
        public void ProcessRole_ReadsOptions()
        {
            var args = new[] { "game.exe", "-videoWindow", "-parentPid", "42" };
            Assert.That(ProcessRole.HasOption(args, ProcessRole.VideoWindowOption), Is.True);
            Assert.That(ProcessRole.HasOption(new[] { "game.exe" }, ProcessRole.VideoWindowOption), Is.False);
            Assert.That(ProcessRole.OptionValue(args, ProcessRole.ParentOption), Is.EqualTo("42"));
            Assert.That(ProcessRole.OptionValue(new[] { "-parentPid" }, ProcessRole.ParentOption), Is.Null);
        }

        [Test]
        public void VideoOut_SharesTheResolumeCalibration()
        {
            Assert.That(TableCalibrationStore.FileNameFor(TableSetups.VideoOut), Is.EqualTo(TableCalibrationStore.FileNameFor(TableSetups.Circle)));
            Assert.That(TableCalibrationStore.For(TableSetups.VideoOut), Is.SameAs(TableCalibrationStore.For(TableSetups.Circle)));
            Assert.That(TableSetups.IsCircle(TableSetups.VideoOut), Is.True);
            Assert.That(TableSetups.IsCircle(TableSetups.TestRig), Is.False);
            Assert.That(TableSetups.Find("videoout"), Is.SameAs(TableSetups.VideoOut));
        }

        [Test]
        public void Menu_OffersTheThreeModes()
        {
            Assert.That(TableSetups.Menu, Is.EqualTo(new[] { TableSetups.Pilot, TableSetups.Circle, TableSetups.VideoOut }));
            foreach (var setup in TableSetups.Menu)
                Assert.That(StaffText.Entries.ContainsKey(setup.DisplayName), Is.True, setup.DisplayName);
        }

        [Test]
        public void StaffText_EveryTranslationKeepsTheValues()
        {
            foreach (var entry in StaffText.Entries)
            {
                var expected = Values(entry.Key);
                foreach (var text in new[] { entry.Value.zh, entry.Value.kk })
                {
                    Assert.That(text, Is.Not.Empty, entry.Key);
                    Assert.That(Values(text), Is.EqualTo(expected), entry.Key);
                }
            }
        }

        [Test]
        public void StaffText_FallsBackToEnglish()
        {
            Assert.That(StaffText.Translate("not in the table", StaffLanguage.Kazakh), Is.EqualTo("not in the table"));
            Assert.That(StaffText.Translate("SAVE", StaffLanguage.English), Is.EqualTo("SAVE"));
            Assert.That(StaffText.Translate("SAVE", StaffLanguage.Chinese), Is.EqualTo("保存"));
        }

        private static List<string> Values(string text)
        {
            var values = new List<string>();
            foreach (Match m in Regex.Matches(text, @"\{[^}]*\}")) values.Add(m.Value);
            values.Sort();
            return values;
        }
    }
}
#endif
