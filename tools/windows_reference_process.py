"""Development-only Windows 10+ process ownership for the resident reference driver.

The job is assigned by CreateProcessW before the first thread runs. Neither stopping
the tree nor checking completion reopens a process by PID. Only stdio is inherited.
See https://learn.microsoft.com/windows/win32/api/processthreadsapi/nf-processthreadsapi-updateprocthreadattribute
and https://learn.microsoft.com/windows/win32/procthread/job-objects.
"""
import ctypes as c
from ctypes import wintypes as w
import os
import subprocess
import time


class _BasicLimits(c.Structure):
    _fields_ = [("process_time", c.c_int64), ("job_time", c.c_int64), ("flags", w.DWORD),
                ("minimum_working_set", c.c_size_t), ("maximum_working_set", c.c_size_t),
                ("active_process_limit", w.DWORD), ("affinity", c.c_size_t),
                ("priority", w.DWORD), ("scheduling", w.DWORD)]


class _ExtendedLimits(c.Structure):
    _fields_ = [("basic", _BasicLimits), ("io_counters", c.c_uint64 * 6),
                ("process_memory", c.c_size_t), ("job_memory", c.c_size_t),
                ("peak_process_memory", c.c_size_t), ("peak_job_memory", c.c_size_t)]


class _Accounting(c.Structure):
    _fields_ = [("times", c.c_int64 * 4), ("page_faults", w.DWORD),
                ("total_processes", w.DWORD), ("active_processes", w.DWORD), ("terminated_processes", w.DWORD)]


class _Startup(c.Structure):
    _fields_ = [("size", w.DWORD), ("reserved", w.LPWSTR), ("desktop", w.LPWSTR), ("title", w.LPWSTR),
                ("x", w.DWORD), ("y", w.DWORD), ("width", w.DWORD), ("height", w.DWORD),
                ("x_chars", w.DWORD), ("y_chars", w.DWORD), ("fill", w.DWORD), ("flags", w.DWORD),
                ("show", w.WORD), ("reserved_size", w.WORD), ("reserved_data", c.c_void_p),
                ("stdin", w.HANDLE), ("stdout", w.HANDLE), ("stderr", w.HANDLE)]


class _StartupEx(c.Structure):
    _fields_ = [("startup", _Startup), ("attributes", c.c_void_p)]


class _ProcessInfo(c.Structure):
    _fields_ = [("process", w.HANDLE), ("thread", w.HANDLE), ("pid", w.DWORD), ("thread_id", w.DWORD)]


class _Kernel:
    def __init__(self):
        dll = c.WinDLL("kernel32", use_last_error=True)
        signatures = {
            "CreateJobObjectW": (w.HANDLE, [c.c_void_p, w.LPCWSTR]),
            "SetInformationJobObject": (w.BOOL, [w.HANDLE, c.c_int, c.c_void_p, w.DWORD]),
            "QueryInformationJobObject": (w.BOOL, [w.HANDLE, c.c_int, c.c_void_p, w.DWORD, c.c_void_p]),
            "TerminateJobObject": (w.BOOL, [w.HANDLE, w.UINT]),
            "GetCurrentProcess": (w.HANDLE, []),
            "DuplicateHandle": (w.BOOL, [w.HANDLE, w.HANDLE, w.HANDLE, c.POINTER(w.HANDLE), w.DWORD, w.BOOL, w.DWORD]),
            "CloseHandle": (w.BOOL, [w.HANDLE]),
            "InitializeProcThreadAttributeList": (w.BOOL, [c.c_void_p, w.DWORD, w.DWORD, c.POINTER(c.c_size_t)]),
            "UpdateProcThreadAttribute": (w.BOOL, [c.c_void_p, w.DWORD, c.c_size_t, c.c_void_p, c.c_size_t, c.c_void_p, c.c_void_p]),
            "DeleteProcThreadAttributeList": (None, [c.c_void_p]),
            "CreateProcessW": (w.BOOL, [w.LPCWSTR, w.LPWSTR, c.c_void_p, c.c_void_p, w.BOOL, w.DWORD,
                                      c.c_void_p, w.LPCWSTR, c.POINTER(_StartupEx), c.POINTER(_ProcessInfo)]),
            "WaitForSingleObject": (w.DWORD, [w.HANDLE, w.DWORD]),
            "GetExitCodeProcess": (w.BOOL, [w.HANDLE, c.POINTER(w.DWORD)])}
        for name, (result, arguments) in signatures.items():
            function = getattr(dll, name)
            function.restype, function.argtypes = result, arguments
            setattr(self, name, function)

    @staticmethod
    def check(result):
        if not result:
            raise c.WinError(c.get_last_error())

    def duplicate(self, handle):
        duplicate = w.HANDLE()
        current = self.GetCurrentProcess()
        self.check(self.DuplicateHandle(current, handle, current, c.byref(duplicate), 0, True, 2))
        return duplicate.value

    def release(self, handles):
        errors = []
        for handle in handles:
            if handle and not self.CloseHandle(handle):
                errors.append(c.WinError(c.get_last_error()))
        return errors


class WindowsReferenceProcess:
    """Owned job/process handles; the lifecycle controller serializes stop and close.

    Waiting/polling can overlap TerminateJobObject, but every waiter must finish before
    close. No job handle is inherited by the child. Closing the owner also stops its job.
    """
    def __init__(self, arguments, log, environment):
        if os.name != "nt":
            raise OSError("Resident reference ownership requires Windows 10 or newer")
        import msvcrt
        self.api = api = _Kernel()
        self.job = None
        self.process = None
        attributes = None
        temporary = []
        primary = None
        try:
            self.job = api.CreateJobObjectW(None, None)
            api.check(self.job)
            limits = _ExtendedLimits()
            limits.basic.flags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; no breakaway.
            api.check(api.SetInformationJobObject(self.job, 9, c.byref(limits), c.sizeof(limits)))
            with open(os.devnull, "rb") as null:
                stdin = api.duplicate(msvcrt.get_osfhandle(null.fileno()))
                temporary.append(stdin)
                stdout = api.duplicate(msvcrt.get_osfhandle(log.fileno()))
                temporary.append(stdout)
                size = c.c_size_t()
                api.InitializeProcThreadAttributeList(None, 2, 0, c.byref(size))
                if not size.value:
                    raise c.WinError(c.get_last_error())
                storage = c.create_string_buffer(size.value)
                api.check(api.InitializeProcThreadAttributeList(storage, 2, 0, c.byref(size)))
                attributes = storage
                inherited = (w.HANDLE * 2)(stdin, stdout)
                jobs = (w.HANDLE * 1)(self.job)
                # HANDLE_LIST and JOB_LIST: payloads stay alive through CreateProcessW.
                for key, payload in [(0x20002, inherited), (0x2000D, jobs)]:
                    api.check(api.UpdateProcThreadAttribute(attributes, 0, key, payload, c.sizeof(payload), None, None))
                startup = _StartupEx()
                startup.startup.size = c.sizeof(startup)
                startup.startup.flags = 0x101  # STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW
                startup.startup.show = 0  # SW_HIDE, including GUI reference processes.
                startup.startup.stdin, startup.startup.stdout, startup.startup.stderr = stdin, stdout, stdout
                startup.attributes = c.cast(attributes, c.c_void_p)
                info = _ProcessInfo()
                command = c.create_unicode_buffer(subprocess.list2cmdline(arguments))
                block = c.create_unicode_buffer("\0".join(key + "=" + value for key, value in sorted(environment.items(), key=lambda item: item[0].upper())) + "\0")
                # Hidden console, Unicode environment, and STARTUPINFOEX attributes.
                api.check(api.CreateProcessW(arguments[0], command, None, None, True, 0x08080400,
                                             block, None, c.byref(startup), c.byref(info)))
                self.process = info.process
                temporary.append(info.thread)
        except BaseException as error:
            primary = error
            raise
        finally:
            if attributes is not None:
                api.DeleteProcThreadAttributeList(attributes)
            errors = api.release(reversed(temporary))
            if primary is not None or errors:
                errors.extend(api.release([self.job, self.process]))
                self.job = self.process = None
                if primary is not None:
                    for error in errors:
                        primary.add_note("Launch cleanup: " + str(error))
                else:
                    raise OSError("Launch cleanup: " + "; ".join(str(error) for error in errors))

    def poll(self):
        state = self.api.WaitForSingleObject(self.process, 0)
        if state == 258:  # WAIT_TIMEOUT
            return None
        if state != 0:
            raise c.WinError(c.get_last_error())
        code = w.DWORD()
        self.api.check(self.api.GetExitCodeProcess(self.process, c.byref(code)))
        return code.value

    def tree_empty(self):
        accounting = _Accounting()
        self.api.check(self.api.QueryInformationJobObject(self.job, 1, c.byref(accounting), c.sizeof(accounting), None))
        return accounting.active_processes == 0

    def terminate_tree(self):
        self.api.check(self.api.TerminateJobObject(self.job, 1))

    def wait_tree(self, timeout_seconds):
        deadline = time.monotonic() + timeout_seconds
        while self.poll() is None or not self.tree_empty():
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise TimeoutError("Owned reference process tree did not exit")
            time.sleep(min(0.01, remaining))
        return self.poll()

    def close(self):
        errors = self.api.release([self.job, self.process])
        self.job = self.process = None
        if errors:
            raise OSError("Handle cleanup: " + "; ".join(str(error) for error in errors))
