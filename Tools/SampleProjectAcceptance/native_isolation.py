"""Launch an owned Windows acceptance worker on a private, non-input desktop."""
import contextlib
import csv
import ctypes as ct
import json
from ctypes import wintypes as wt
import os
from pathlib import Path
import re
import subprocess
import sys
import time
import uuid

JOB_ENV = "OMNI_ACCEPT_DIRECT_JOB"
DESKTOP_ENV = "OMNI_ACCEPT_DIRECT_DESKTOP"


class BasicLimits(ct.Structure):
    _fields_ = [
        ("process_time", ct.c_longlong), ("job_time", ct.c_longlong),
        ("flags", wt.DWORD), ("min_working_set", ct.c_size_t),
        ("max_working_set", ct.c_size_t), ("process_limit", wt.DWORD),
        ("affinity", ct.c_size_t), ("priority", wt.DWORD), ("scheduling", wt.DWORD),
    ]


class ExtendedLimits(ct.Structure):
    _fields_ = [
        ("basic", BasicLimits), ("io_counters", ct.c_ulonglong * 6),
        ("process_memory", ct.c_size_t), ("job_memory", ct.c_size_t),
        ("peak_process_memory", ct.c_size_t), ("peak_job_memory", ct.c_size_t),
    ]


class StartupInfo(ct.Structure):
    _fields_ = [
        ("size", wt.DWORD), ("reserved", wt.LPWSTR), ("desktop", wt.LPWSTR),
        ("title", wt.LPWSTR), ("dimensions", wt.DWORD * 7), ("flags", wt.DWORD),
        ("show", wt.WORD), ("reserved_size", wt.WORD), ("reserved_data", wt.LPVOID),
        ("stdin", wt.HANDLE), ("stdout", wt.HANDLE), ("stderr", wt.HANDLE),
    ]


class StartupInfoEx(ct.Structure):
    _fields_ = [("startup", StartupInfo), ("attributes", wt.LPVOID)]


class ProcessInfo(ct.Structure):
    _fields_ = [("process", wt.HANDLE), ("thread", wt.HANDLE),
                ("pid", wt.DWORD), ("tid", wt.DWORD)]


class Windows:
    def __init__(self):
        if os.name != "nt":
            raise RuntimeError("Direct isolation requires Windows.")
        self.kernel = self.load("kernel32")
        self.user = self.load("user32")
        self.create_mutex = self.bind(self.kernel, "CreateMutexW", wt.HANDLE, wt.LPVOID, wt.BOOL, wt.LPCWSTR)
        self.create_job = self.bind(self.kernel, "CreateJobObjectW", wt.HANDLE, wt.LPVOID, wt.LPCWSTR)
        self.open_job = self.bind(self.kernel, "OpenJobObjectW", wt.HANDLE, wt.DWORD, wt.BOOL, wt.LPCWSTR)
        self.set_job = self.bind(self.kernel, "SetInformationJobObject", wt.BOOL,
                                 wt.HANDLE, ct.c_int, wt.LPVOID, wt.DWORD)
        self.assign = self.bind(self.kernel, "AssignProcessToJobObject", wt.BOOL, wt.HANDLE, wt.HANDLE)
        self.in_job = self.bind(self.kernel, "IsProcessInJob", wt.BOOL, wt.HANDLE, wt.HANDLE, ct.POINTER(wt.BOOL))
        self.terminate_job = self.bind(self.kernel, "TerminateJobObject", wt.BOOL, wt.HANDLE, wt.UINT)
        self.query_job = self.bind(self.kernel, "QueryInformationJobObject", wt.BOOL,
                                   wt.HANDLE, ct.c_int, wt.LPVOID, wt.DWORD, wt.LPVOID)
        self.close = self.bind(self.kernel, "CloseHandle", wt.BOOL, wt.HANDLE)
        self.process = self.bind(self.kernel, "CreateProcessW", wt.BOOL,
                                 wt.LPCWSTR, wt.LPWSTR, wt.LPVOID, wt.LPVOID, wt.BOOL,
                                 wt.DWORD, wt.LPVOID, wt.LPCWSTR,
                                 ct.POINTER(StartupInfoEx), ct.POINTER(ProcessInfo))
        self.init_attributes = self.bind(self.kernel, "InitializeProcThreadAttributeList", wt.BOOL,
                                         wt.LPVOID, wt.DWORD, wt.DWORD, ct.POINTER(ct.c_size_t))
        self.set_attribute = self.bind(self.kernel, "UpdateProcThreadAttribute", wt.BOOL,
                                        wt.LPVOID, wt.DWORD, ct.c_size_t, wt.LPVOID,
                                        ct.c_size_t, wt.LPVOID, wt.LPVOID)
        self.delete_attributes = self.bind(self.kernel, "DeleteProcThreadAttributeList", None, wt.LPVOID)
        self.resume = self.bind(self.kernel, "ResumeThread", wt.DWORD, wt.HANDLE)
        self.current_process = self.bind(self.kernel, "GetCurrentProcess", wt.HANDLE)
        self.current_thread = self.bind(self.kernel, "GetCurrentThreadId", wt.DWORD)
        self.affinity = self.bind(self.kernel, "GetProcessAffinityMask", wt.BOOL,
                                  wt.HANDLE, ct.POINTER(ct.c_size_t), ct.POINTER(ct.c_size_t))
        self.create_desktop = self.bind(self.user, "CreateDesktopW", wt.HANDLE,
                                       wt.LPCWSTR, wt.LPCWSTR, wt.LPVOID, wt.DWORD, wt.DWORD, wt.LPVOID)
        self.close_desktop = self.bind(self.user, "CloseDesktop", wt.BOOL, wt.HANDLE)
        self.thread_desktop = self.bind(self.user, "GetThreadDesktop", wt.HANDLE, wt.DWORD)
        self.open_input_desktop = self.bind(self.user, "OpenInputDesktop", wt.HANDLE, wt.DWORD, wt.BOOL, wt.DWORD)
        self.object_info = self.bind(self.user, "GetUserObjectInformationW", wt.BOOL,
                                    wt.HANDLE, ct.c_int, wt.LPVOID, wt.DWORD, wt.LPVOID)

    @staticmethod
    def load(name):
        return ct.WinDLL(name, use_last_error=True)

    @staticmethod
    def bind(library, name, result, *arguments):
        function = getattr(library, name)
        function.restype = result
        function.argtypes = arguments
        return function

    @staticmethod
    def checked(result):
        if not result:
            raise ct.WinError(ct.get_last_error())
        return result

    def desktop_name(self, handle):
        name = ct.create_unicode_buffer(256)
        self.checked(self.object_info(handle, 2, name, ct.sizeof(name), None))
        return name.value

    def input_desktop(self):
        handle = self.checked(self.open_input_desktop(0, False, 1))
        try:
            return self.desktop_name(handle)
        finally:
            self.checked(self.close_desktop(handle))

    def configure_job(self, job):
        process, system = ct.c_size_t(), ct.c_size_t()
        self.checked(self.affinity(self.current_process(), ct.byref(process), ct.byref(system)))
        first = process.value & -process.value
        remaining = process.value ^ first
        limits = ExtendedLimits()
        # KILL_ON_JOB_CLOSE | AFFINITY. Child shader/compiler processes inherit both.
        limits.basic.flags = 0x2000 | 0x10
        limits.basic.affinity = first | (remaining & -remaining)
        self.checked(self.set_job(job, 9, ct.byref(limits), ct.sizeof(limits)))

    def spawn(self, arguments, env, cwd, desktop, handles):
        size = ct.c_size_t()
        self.init_attributes(None, 1, 0, ct.byref(size))
        attributes = ct.create_string_buffer(size.value)
        self.checked(self.init_attributes(attributes, 1, 0, ct.byref(size)))
        try:
            inherited = (wt.HANDLE * len(handles))(*handles)
            # PROC_THREAD_ATTRIBUTE_HANDLE_LIST limits inheritance to the three streams.
            self.checked(self.set_attribute(attributes, 0, 0x20002, inherited,
                                            ct.sizeof(inherited), None, None))
            info = StartupInfoEx()
            info.startup.size = ct.sizeof(info)
            info.startup.desktop = desktop
            info.startup.flags = 0x100
            info.startup.stdin, info.startup.stdout, info.startup.stderr = handles
            info.attributes = ct.cast(attributes, wt.LPVOID)
            block = ct.create_unicode_buffer("\0".join(
                f"{name}={value}" for name, value in sorted(env.items(), key=lambda item: item[0].upper())
            ) + "\0\0")
            command = ct.create_unicode_buffer(subprocess.list2cmdline([str(arg) for arg in arguments]))
            child = ProcessInfo()
            self.checked(self.process(str(arguments[0]), command, None, None, True, 0x08080404,
                                      block, str(cwd), ct.byref(info), ct.byref(child)))
            return child
        finally:
            self.delete_attributes(attributes)

    def drain(self, job):
        # JOBOBJECT_BASIC_ACCOUNTING_INFORMATION has 4 counters after the four times.
        counters = (ct.c_ulonglong * 6)()
        def active():
            self.checked(self.query_job(job, 1, ct.byref(counters), ct.sizeof(counters), None))
            return (counters[5] & 0xffffffff)

        if active() == 0:
            return
        self.checked(self.terminate_job(job, 2))
        deadline = time.monotonic() + 30
        while active():
            if time.monotonic() >= deadline:
                raise RuntimeError("Owned Job did not become empty.")
            time.sleep(0.1)


def verify_worker():
    windows = Windows()
    job_name = os.environ.get(JOB_ENV, "")
    desktop_name = os.environ.get(DESKTOP_ENV, "")
    if not re.fullmatch(r"Local\\OmniAcceptanceJob-[a-f0-9]{32}", job_name):
        raise RuntimeError("Missing direct worker Job identity.")
    if not re.fullmatch(r"OmniRender_[a-f0-9]{32}", desktop_name):
        raise RuntimeError("Missing direct worker desktop identity.")
    job = windows.checked(windows.open_job(4, False, job_name))
    try:
        inside = wt.BOOL()
        windows.checked(windows.in_job(windows.current_process(), job, ct.byref(inside)))
        thread_desktop = windows.desktop_name(windows.thread_desktop(windows.current_thread()))
        if not inside.value or thread_desktop != desktop_name or thread_desktop == windows.input_desktop():
            raise RuntimeError(f"Direct worker isolation mismatch (inJob={bool(inside.value)}, desktop={thread_desktop!r}).")
    finally:
        windows.checked(windows.close(job))


def ensure_editor_slot(env):
    executable = Path(os.environ["SystemRoot"]) / "System32" / "tasklist.exe"
    listing = subprocess.check_output(
        [str(executable), "/FI", "IMAGENAME eq Unity.exe", "/FO", "CSV", "/NH"],
        env=env, text=True, errors="replace", creationflags=subprocess.CREATE_NO_WINDOW)
    if any(row and row[0].lower() == "unity.exe" for row in csv.reader(listing.splitlines())):
        raise RuntimeError("Another Unity Editor is running; the local acceptance did not start.")


def run_worker(arguments, env, cwd, logs, *, probe=False):
    import _winapi
    import msvcrt

    windows = Windows()
    nonce = uuid.uuid4().hex
    job_name = "Local\\OmniAcceptanceJob-" + nonce
    desktop_name = "OmniRender_" + nonce
    cwd, logs = Path(cwd), Path(logs)
    logs.mkdir()
    output = logs / "stdout.log"
    errors = logs / "stderr.log"
    env = {**env, JOB_ENV: job_name, DESKTOP_ENV: desktop_name,
           "OMNI_ACCEPT_ISOLATION_REQUIRED": "1", "DOTNET_PROCESSOR_COUNT": "2"}
    env.pop("OMNI_ACCEPT_BGO_JOB", None)

    with contextlib.ExitStack() as stack:
        ct.set_last_error(0)
        mutex = windows.checked(windows.create_mutex(None, False, "Local\\OmniAcceptancePrimaryGpu"))
        already_exists = ct.get_last_error() == 183
        stack.callback(windows.close, mutex)
        if already_exists:
            raise RuntimeError("A direct acceptance run already holds the local GPU slot.")
        if not probe:
            ensure_editor_slot(env)
        job = windows.checked(windows.create_job(None, job_name))
        stack.callback(windows.close, job)
        windows.configure_job(job)
        desktop = windows.checked(windows.create_desktop(desktop_name, None, None, 0, 0xC3, None))
        stack.callback(lambda: windows.checked(windows.close_desktop(desktop)))
        stack.callback(windows.drain, job)
        before = windows.input_desktop()
        if before == desktop_name:
            raise RuntimeError("Acceptance desktop unexpectedly became the input desktop.")

        with open(os.devnull, "rb") as stdin, output.open("xb") as stdout, errors.open("xb") as stderr:
            handles = [msvcrt.get_osfhandle(stream.fileno()) for stream in (stdin, stdout, stderr)]
            for handle in handles:
                os.set_handle_inheritable(handle, True)
            try:
                child = windows.spawn(arguments, env, cwd, "WinSta0\\" + desktop_name, handles)
                process, thread = child.process, child.thread
            finally:
                for handle in handles:
                    os.set_handle_inheritable(handle, False)

        stack.callback(windows.close, process)
        stack.callback(windows.close, thread)
        if not windows.assign(job, process):
            error = ct.WinError(ct.get_last_error())
            _winapi.TerminateProcess(process, 2)
            raise error
        if windows.resume(thread) == 0xffffffff:
            raise ct.WinError(ct.get_last_error())
        while _winapi.WaitForSingleObject(process, 1000) != 0:
            pass
        code = _winapi.GetExitCodeProcess(process)
        windows.drain(job)
        after = windows.input_desktop()
        if after == desktop_name:
            raise RuntimeError("Acceptance desktop unexpectedly became the input desktop.")

    (logs / "result.json").write_text(json.dumps({
        "pid": child.pid, "exitCode": code, "job": job_name, "desktop": desktop_name,
        "inputDesktopBefore": before, "inputDesktopAfter": after, "cleanupVerified": True,
    }, indent=2), encoding="utf-8")
    return code


if __name__ == "__main__":
    if sys.argv[1:] == ["--probe-child"]:
        verify_worker()
        print("Direct desktop and Job verified.")
    else:
        raise SystemExit("This module is launched by the acceptance runner.")
