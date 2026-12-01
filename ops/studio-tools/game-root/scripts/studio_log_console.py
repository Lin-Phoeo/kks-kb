"""Launch Studio with a separate read-only file-log console."""
from pathlib import Path
import argparse
import csv
import ctypes
from ctypes import wintypes
import datetime
import io
import os
import shutil
import subprocess
import time

def process_executable(pid):
    api = ctypes.WinDLL('kernel32', use_last_error=True)
    api.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
    api.OpenProcess.restype = wintypes.HANDLE
    api.CloseHandle.argtypes = (wintypes.HANDLE,)
    api.QueryFullProcessImageNameW.argtypes = (wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD))
    handle = api.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        if ctypes.get_last_error() in (87, 1168):  # exited during enumeration
            return None
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        size = wintypes.DWORD(32768)
        image = ctypes.create_unicode_buffer(size.value)
        if not api.QueryFullProcessImageNameW(handle, 0, image, ctypes.byref(size)):
            if ctypes.get_last_error() in (6, 87, 1168):
                return None
            raise ctypes.WinError(ctypes.get_last_error())
        return Path(image.value)
    finally:
        api.CloseHandle(handle)

def studio_ids(executable):
    result = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq CharaStudio.exe', '/FO', 'CSV', '/NH'],
                            capture_output=True, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    rows = csv.reader(io.StringIO(result.stdout.decode('ascii', errors='replace')))
    candidates = (int(row[1]) for row in rows if len(row) > 1 and row[0].lower() == 'charastudio.exe' and row[1].isdigit())
    return [pid for pid in candidates if process_executable(pid) == executable]

def preflight(game):
    host = Path(os.environ['LOCALAPPDATA'])/'Microsoft/WindowsApps/pwsh.exe'
    if not host.is_file():
        host = Path(os.environ['SystemRoot'])/'System32/WindowsPowerShell/v1.0/powershell.exe'
    subprocess.run([str(host), '-NoLogo', '-NoProfile', '-NonInteractive', '-File',
                    str(game/'tools/Kks-LaunchPreflight.ps1'), '-GameRoot', str(game),
                    '-Entry', 'CharaStudio.exe'], check=True, cwd=game)

def follow(game, start=True):
    executable=game/'CharaStudio.exe';log=game/'BepInEx/LogOutput.log'
    if not executable.is_file():raise ValueError('CharaStudio.exe was not found in the game folder.')
    existing=studio_ids(executable);owned=None
    folder=game/'.scratch/studio-session-logs'/datetime.datetime.now().strftime('%Y%m%d-%H%M%S-%f')
    folder.mkdir(parents=True,exist_ok=False)
    if log.exists() and not existing:shutil.copy2(log,folder/'previous-LogOutput.log')
    if not existing and start:
        preflight(game)
        owned=subprocess.Popen([str(executable)],cwd=game)
        print('Started Studio PID',owned.pid,flush=True)
    elif existing:print('Attached to existing Studio PID(s):',', '.join(map(str,existing)),flush=True)
    else:print('Waiting for Studio to start.',flush=True)
    print('Read-only log viewer. Closing this window does not close Studio.',flush=True)
    print('Full logs:',log,flush=True)
    position=0;handle=None;identity=None;seen=bool(existing or owned);last_check=0;ended=None
    try:
        while True:
            if log.exists():
                stat=log.stat();current_identity=(stat.st_dev,stat.st_ino)
                if handle is None or current_identity!=identity or stat.st_size<position:
                    if handle:handle.close()
                    handle=log.open('rb');identity=current_identity;position=0
                    if existing:
                        data=handle.read();last=b'\n'.join(data.splitlines()[-80:]);print(last.decode('utf-8',errors='replace'),flush=True)
                        position=handle.tell();existing=[]
                    else:print('\n--- Studio log started or reset ---',flush=True)
                data=handle.read()
                if data:
                    position=handle.tell()
                    # Display truncation never alters the source or archived log.
                    for line in data.decode('utf-8',errors='replace').splitlines():
                        print(line if len(line)<=1000 else line[:1000]+' ... [full line in log file]',flush=True)
            now=time.monotonic()
            if now-last_check>=3:
                active=owned.poll() is None if owned else bool(studio_ids(executable));last_check=now
                seen=seen or active
                if seen and not active:
                    ended=ended or now
                    if now-ended>=3:break
                else:ended=None
            time.sleep(.25)
    except KeyboardInterrupt:
        print('\nViewer detached. Studio was not stopped.',flush=True)
    finally:
        if handle:handle.close()
        if log.exists():shutil.copy2(log,folder/'LogOutput.log')
        print('Log snapshot saved to:',folder,flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--game',type=Path,required=True);parser.add_argument('--attach-only',action='store_true')
    args=parser.parse_args()
    failed=False
    try:follow(args.game.resolve(),not args.attach_only)
    except (OSError,ValueError,subprocess.SubprocessError) as error:
        print('Log viewer error:',error,flush=True);failed=True
    try:input('Press Enter to close the log viewer. ')
    except (EOFError,KeyboardInterrupt):pass
    raise SystemExit(int(failed))
