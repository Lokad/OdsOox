import ctypes
import gc
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from reference_lifecycle import OwnedReference
from windows_reference_process import WindowsReferenceProcess
from reference_child import python_executable


@unittest.skipUnless(os.name == "nt", "Windows Job Object integration")
class WindowsOwnershipTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="OdsOox-reference-jobs-")
        self.directory = Path(self.temporary.name).resolve()
        self.assertEqual(Path(tempfile.gettempdir()).resolve(), self.directory.parent)
        self.addCleanup(self.temporary.cleanup)
        self.log = (self.directory / "child.log").open("wb")
        self.addCleanup(self.log.close)
        self.child = self.directory / "child with spaces.py"
        self.child.write_bytes(Path(__file__).with_name("reference_child.py").read_bytes())

    def launch(self, *arguments):
        process = WindowsReferenceProcess([python_executable(), str(self.child), *arguments], self.log,
                                          dict(os.environ, ODS_TEST="Unicode 世界"))
        self.addCleanup(process.close)
        return process

    def test_exit_arguments_unicode_environment_and_stdio_handles(self):
        record = self.directory / "record.json"
        process = self.launch("echo", str(record), "a b", 'quote"back\\', "世界")
        owner = OwnedReference(process)
        self.assertEqual(0, owner.wait(5))
        result = owner.cleanup(1)
        self.assertTrue(result["treeEmpty"])
        self.assertEqual([], result["errors"])
        self.assertEqual(dict(arguments=["a b", 'quote"back\\', "世界"], value="Unicode 世界"), json.loads(record.read_text(encoding="utf-8")))

    def test_exited_launcher_cannot_hide_a_live_descendant_or_kill_a_sibling(self):
        sibling = self.launch("sleep")
        sibling_owner = OwnedReference(sibling)
        try:
            process = self.launch("descendant")
            deadline = time.monotonic() + 5
            while process.poll() is None and time.monotonic() < deadline:
                time.sleep(0.01)
            self.assertEqual(0, process.poll())
            self.assertFalse(process.tree_empty())
            with self.assertRaises(TimeoutError):
                process.wait_tree(0.02)
            result = OwnedReference(process).cleanup(5)
            self.assertTrue(result["treeEmpty"])
            self.assertTrue(result["forced"])
            self.assertEqual([], result["errors"])
            self.assertIsNone(sibling.poll())
        finally:
            result = sibling_owner.cleanup(5)
            self.assertTrue(result["treeEmpty"])
            self.assertEqual([], result["errors"])

    def test_last_job_handle_close_stops_the_owned_process(self):
        process = self.launch("sleep")
        monitor = process.api.duplicate(process.process)
        try:
            self.assertIsNone(process.poll())
            process.close()
            self.assertEqual(0, process.api.WaitForSingleObject(monitor, 5000))
        finally:
            process.api.release([monitor])

    def test_stop_after_natural_exit_is_harmless(self):
        process = self.launch("echo", str(self.directory / "record.json"))
        owner = OwnedReference(process)
        self.assertEqual(0, owner.wait(5))
        owner.stop("exit race")
        self.assertEqual([], owner.cleanup(1)["errors"])

    def test_failed_launch_does_not_accumulate_kernel_handles(self):
        api = ctypes.WinDLL("kernel32", use_last_error=True)
        api.GetCurrentProcess.restype = ctypes.c_void_p
        api.GetProcessHandleCount.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong)]

        def count():
            value = ctypes.c_ulong()
            self.assertTrue(api.GetProcessHandleCount(api.GetCurrentProcess(), ctypes.byref(value)))
            return value.value
        missing = str(self.directory / "missing.exe")
        with self.assertRaises(OSError):
            WindowsReferenceProcess([missing], self.log, dict(os.environ))
        gc.collect()
        before = count()
        for _ in range(20):
            with self.assertRaises(OSError):
                WindowsReferenceProcess([missing], self.log, dict(os.environ))
        gc.collect()
        self.assertLessEqual(count(), before + 2)

    def test_abrupt_driver_exit_closes_its_noninherited_job_handle(self):
        marker = self.directory / "server-pid.txt"
        driver = subprocess.Popen([python_executable(), str(self.child), "driver", str(Path(__file__).resolve().parents[1]), str(marker)],
                                  stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
        monitor = None
        api = ctypes.WinDLL("kernel32", use_last_error=True)
        api.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
        api.OpenProcess.restype = ctypes.c_void_p
        api.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
        api.CloseHandle.argtypes = [ctypes.c_void_p]
        try:
            deadline = time.monotonic() + 5
            while not marker.exists() and driver.poll() is None and time.monotonic() < deadline:
                time.sleep(0.01)
            self.assertTrue(marker.exists())
            # PID is used only to acquire a read-only observation handle, never for termination.
            monitor = api.OpenProcess(0x00100000, False, int(marker.read_text(encoding="ascii")))
            self.assertTrue(monitor)
            self.assertEqual(258, api.WaitForSingleObject(monitor, 0))
            marker.with_suffix(".exit").write_text("exit", encoding="ascii")
            driver.communicate(timeout=5)
            self.assertNotEqual(0, driver.returncode)
            self.assertEqual(0, api.WaitForSingleObject(monitor, 5000))
        finally:
            marker.with_suffix(".exit").write_text("exit", encoding="ascii")
            driver.communicate(timeout=5)  # Drain inherited pipes after the owned descendants exit.
            if monitor:
                api.CloseHandle(monitor)


if __name__ == "__main__":
    unittest.main()
