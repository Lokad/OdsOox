"""Small real processes used by Windows ownership controls; no reference installation needed."""
import ctypes
import json
import os
from pathlib import Path
import subprocess
import sys
import time


def python_executable():
    executable = Path(sys.executable)
    # The pinned embedded interpreter reports its runtime directory here.
    if executable.is_dir():
        executable = executable.parent / "python.exe"
    if not executable.is_file():
        raise RuntimeError("Cannot find the child-process test interpreter")
    return str(executable)


def main():
    mode = sys.argv[1]
    if mode == "echo":
        Path(sys.argv[2]).write_text(json.dumps(dict(arguments=sys.argv[3:], value=os.environ["ODS_TEST"])), encoding="utf-8")
    elif mode == "sleep":
        time.sleep(60)
    elif mode == "descendant":
        subprocess.Popen([python_executable(), __file__, "sleep"])
    elif mode == "driver":
        sys.path.insert(0, sys.argv[2])
        from windows_reference_process import WindowsReferenceProcess
        process = WindowsReferenceProcess([python_executable(), __file__, "sleep"], sys.stdout.buffer, dict(os.environ))
        get_id = ctypes.WinDLL("kernel32", use_last_error=True).GetProcessId
        get_id.argtypes, get_id.restype = [ctypes.c_void_p], ctypes.c_ulong
        marker = Path(sys.argv[3])
        pending = marker.with_suffix(".pending")
        pending.write_text(str(get_id(process.process)), encoding="ascii")
        pending.replace(marker)
        deadline = time.monotonic() + 60
        while not marker.with_suffix(".exit").exists() and time.monotonic() < deadline:
            time.sleep(0.005)
        os._exit(99)  # Abrupt interpreter exit, including when Python has an outer launcher.
    else:
        raise ValueError("Unknown process control: " + mode)


if __name__ == "__main__":
    main()
