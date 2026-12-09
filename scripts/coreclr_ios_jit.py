"""LLDB authorization for the independent CoreCLR RX/RW backend experiment."""
import lldb
import struct
import time
import os

authorization_stats = {"requests": 0, "pages": 0, "seconds": 0.0}


def _read(process, address, length):
    error = lldb.SBError()
    data = process.ReadMemory(address, length, error)
    if error.Fail() or len(data) != length:
        raise RuntimeError("memory read failed: " + str(error))
    return data


def _write(process, address, data):
    error = lldb.SBError()
    if process.WriteMemory(address, data, error) != len(data) or error.Fail():
        raise RuntimeError("memory write failed: " + str(error))


def _authorize(process, base, length):
    if not base or base % 16384 or length <= 0 or length > 128 * 1024 * 1024:
        raise RuntimeError("invalid RX allocation request")
    started = time.monotonic()
    if length >= 65536:
        print(f"RAL CoreCLR: authorizing {length / (1024 * 1024):.1f} MiB of executable memory", flush=True)
    step = 1024 * 1024 if length >= 65536 else 16384
    for offset in range(0, length, step):
        count = min(step, length - offset) if length >= 65536 else 1
        _write(process, base + offset, _read(process, base + offset, count))
    authorization_stats["requests"] += 1
    authorization_stats["pages"] += (length + 16383) // 16384
    authorization_stats["seconds"] += time.monotonic() - started
    if length >= 65536:
        print(f"RAL CoreCLR: authorization finished in {time.monotonic() - started:.1f}s", flush=True)


def exception_probe(frame, location, internal_dict):
    """Inspect the original exception before a failing native unwind hides it."""
    process = frame.GetThread().GetProcess()
    address = frame.FindRegister("x0").GetValueAsUnsigned()
    error = lldb.SBError()
    for _ in range(4):
        data = process.ReadMemory(address, 112, error)
        if error.Fail() or len(data) != 112:
            print("RAL exception probe: cannot read object", hex(address), error)
            break
        message = struct.unpack_from('<Q', data, 16)[0]
        inner = struct.unpack_from('<Q', data, 32)[0]
        hresult = struct.unpack_from('<I', data, 108)[0]
        text = '<message not initialized>'
        if message:
            header = process.ReadMemory(message, 12, error)
            if error.Success() and len(header) == 12:
                count = struct.unpack_from('<I', header, 8)[0]
                if count < 8192:
                    text = process.ReadMemory(message + 12, count * 2, error).decode('utf-16-le', errors='replace')
        print('RAL original exception:', hex(hresult), text)
        if not inner: break
        address = inner
    return True


def install_exception_probe(debugger):
    debugger.HandleCommand('settings set target.skip-prologue false')
    bp = debugger.GetSelectedTarget().BreakpointCreateByName('IL_Throw')
    bp.SetScriptCallbackFunction(__name__ + '.exception_probe')


def code_ready(frame, location, internal_dict):
    process = frame.GetThread().GetProcess()
    base = frame.FindRegister("x0").GetValueAsUnsigned()
    length = frame.FindRegister("x1").GetValueAsUnsigned()
    acknowledgement = frame.FindRegister("x2").GetValueAsUnsigned()
    stack = frame.FindRegister("sp").GetValueAsUnsigned()
    if not base or base % 16384 or not (stack <= acknowledgement < stack + 1024 * 1024) or length == 0 or length > 128 * 1024 * 1024:
        print("RAL CoreCLR: invalid RX allocation request")
        return True
    try:
        _authorize(process, base, length)
        _write(process, acknowledgement, b"\x01\x00\x00\x00")
        if os.environ.get("RAL_JIT_COMPANION") == "1" and frame.GetFunctionName() == "RAL_CoreClrProbeReady":
            print("RAL_COMPANION_PROBE_OK", flush=True)
    except Exception as error:
        print("RAL CoreCLR: authorization failed:", error)
        return True
    return False


def __lldb_init_module(debugger, internal_dict):
    debugger.HandleCommand("settings set target.process.disable-memory-cache true")
    debugger.HandleCommand("settings set platform.plugin.darwin.ignored-exceptions EXC_BAD_ACCESS")
    debugger.HandleCommand("process handle -p true -s false -n false SIGSEGV SIGBUS SIGPIPE SIGUSR1 SIGUSR2 SIGKILL")
    target = debugger.GetSelectedTarget()
    breakpoint = target.BreakpointCreateByName("ral_coreclr_code_ready")
    breakpoint.SetScriptCallbackFunction(__name__ + ".code_ready")
    probe = target.BreakpointCreateByName("RAL_CoreClrProbeReady")
    probe.SetScriptCallbackFunction(__name__ + ".code_ready")
    print("RAL CoreCLR: waiting for RX allocation authorization requests")
