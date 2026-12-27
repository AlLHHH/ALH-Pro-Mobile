"""Host-side checks for launch diagnostics. No device is opened here."""

import contextlib
import io
import subprocess
import unittest
from unittest.mock import call, patch

from android_checks import PKG, launch_events, launch_summary, smoke, start_cold

LOG = f"""100.000 551 580 I ActivityTaskManager: START u0 {{cmp={PKG}/.FlutterHome}}
100.080 551 581 I am_proc_start: [0,212,10192,{PKG},next-top-activity]
100.090 551 581 I am_proc_bound: [0,212,{PKG}]
100.100 213 213 I ALHStartup: application
100.140 212 212 I ALHStartup: application
100.150 212 213 I ALHStartup: diagnostics
100.280 212 212 I wm_on_create_called: [1,{PKG}.FlutterHome,performCreate,50]
100.300 212 212 I wm_on_resume_called: [1,{PKG}.FlutterHome,RESUME_ACTIVITY,20]
100.450 551 581 I ActivityTaskManager: Displayed {PKG}/.FlutterHome for user 0
100.520 212 213 I ALHStartup: preferences
100.540 551 581 I am_anr: [0,888,com.other.app]
"""


class LaunchChecks(unittest.TestCase):
    def test_markers_are_timed_and_scoped(self):
        self.assertEqual(
            launch_summary(LOG),
            "start=0ms process=80ms bound=90ms application=140ms diagnostics=150ms "
            "created=280ms resumed=300ms displayed=450ms preferences=520ms",
        )
        self.assertEqual(launch_events("malformed"), {})

    def run_launch(self, result, log=LOG):
        def device(*args):
            if "am" in args:
                if isinstance(result, Exception):
                    raise result
                return result
            if "pidof" in args:
                return "212"
            if "-d" in args:
                return log
            return ""

        self.output = io.StringIO()
        with contextlib.redirect_stdout(self.output), patch(
            "android_checks.time.sleep"
        ):
            return start_cold(device)

    def test_late_frame_cannot_convert_timeout_to_pass(self):
        with self.assertRaisesRegex(RuntimeError, "timeout"):
            self.run_launch("Status: timeout\nWaitTime: 10288")
        self.assertIn("displayed=450ms", self.output.getvalue())

    def test_adb_timeout_keeps_original_error(self):
        with self.assertRaises(subprocess.TimeoutExpired):
            self.run_launch(subprocess.TimeoutExpired("adb", 60))
        self.assertIn("bound=90ms", self.output.getvalue())

    def test_anr_and_crash_even_after_first_frame(self):
        for marker in ("am_anr", "am_crash"):
            with self.assertRaisesRegex(RuntimeError, "Crash or ANR"):
                self.run_launch(
                    "Status: ok", LOG + f"101.003 551 583 I {marker}: [0,212,{PKG}]"
                )

    def test_unrelated_packages_cannot_fail_a_launch(self):
        log = LOG + f"101.003 551 583 I am_crash: [0,212,{PKG}.test]\n"
        log += f"101.004 551 583 I am_anr: [0,212,other.{PKG}]\n"
        self.assertEqual(self.run_launch("Status: ok", log), "212")

    def test_isolated_profile_reset_is_only_for_media_tests(self):
        for media in (False, True):
            with self.subTest(media=media), patch("android_checks.native"), patch(
                "android_checks.isolated_avd"
            ) as avd, patch("android_checks.start_cold", side_effect=StopIteration):
                device = avd.return_value.__enter__.return_value
                device.return_value = "Success"
                with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(StopIteration):
                    smoke("test.apk", "test", 5588, media)
                reset = call("shell", "pm", "clear", PKG)
                self.assertEqual(device.call_args_list.count(reset), int(media))
                if media:
                    install = call("install", "-r", "test.apk", timeout=180)
                    self.assertLess(device.call_args_list.index(install), device.call_args_list.index(reset))

    def test_failed_profile_reset_stops_media_tests_before_launch(self):
        def result(*args, **kwargs):
            return "Failed" if args[:3] == ("shell", "pm", "clear") else "Success"

        with patch("android_checks.native"), patch("android_checks.isolated_avd") as avd, patch(
            "android_checks.start_cold"
        ) as launch:
            avd.return_value.__enter__.return_value.side_effect = result
            with contextlib.redirect_stdout(io.StringIO()), self.assertRaisesRegex(RuntimeError, "profile"):
                smoke("test.apk", "test", 5588, True)
            launch.assert_not_called()

    def test_missing_event_buffer_does_not_invent_timings(self):
        self.assertEqual(self.run_launch("Status: ok\nTotalTime: 313", ""), "212")
        self.assertIn("no launch events", self.output.getvalue())


if __name__ == "__main__":
    unittest.main()
