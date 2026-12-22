"""Bounded Windows device adapter runtime; all launch paths require runner context.

Only artifacts.local.json supplies local paths, credentials references and accounts.
Self-test never calls Client or changes locks/quarantine.
"""
import argparse
import contextlib
import csv
import ctypes
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import subprocess
import sys
import tempfile
import time
import uuid

HERE = Path(__file__).resolve().parent
CHECKS = runpy.run_path(str(HERE/'adapter_checks.py'))
need = CHECKS['need']
JOBS = {job: tuple(name for name, owner in CHECKS['REQUIREMENTS'].items() if owner == job)
        for job in ('R01','R02','R03','R04','R05')}
MEMORY_PHASES = ('memory-before','replacement','fallback','retry','clear','memory-after')


def digest(path):
    h = hashlib.sha256()
    with Path(path).open('rb') as stream:
        for part in iter(lambda: stream.read(1024*1024), b''):
            h.update(part)
    return h.hexdigest()


def current_pack(root):
    root = Path(root).resolve()
    name = (root/'CURRENT').read_text().strip()
    need(bool(re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._-]*', name)) and name not in ('.','..'),
         'CURRENT must contain one immutable folder name')
    pack = (root/name).resolve()
    need(pack.parent == root and pack.is_dir(), 'CURRENT pack is absent or escapes pack root')
    return pack


def encrypt_password(password, machine):
    need(bool(password) and bool(machine), 'password and machine key required')
    # Crypter.Encrypt uses ASCII bytes, not Unicode codepoints. Reject rather
    # than silently changing a password that the client's encoding cannot hold.
    raw = password.encode('ascii')
    key = machine.encode('ascii')
    return '1-'+''.join(f'{value ^ key[index % len(key)]:02X}' for index,value in enumerate(raw))


def validate_accounts(accounts, four=False):
    need(len(accounts) == (4 if four else 1), 'R03 needs exactly four accounts; other jobs need one')
    names = [a.get('user','') for a in accounts]
    need(all(re.fullmatch(r'[A-Za-z0-9_-]+', name) for name in names), 'account list is absent or invalid')
    need(len({name.casefold() for name in names}) == len(names), 'accounts must be distinct')
    need(all(a.get('staff') is True for a in accounts), 'every account needs coordinator staff confirmation')
    return accounts


def release_quarantine(holds, marker, verified):
    if verified:
        for hold in holds:
            if hold.is_file() and hold.read_text() == marker:
                hold.unlink()


def owns_job(text,out):
    match=re.search(r'\bjob=(.+?)(?: pid=|;|\r?$)',text,re.M)
    if not match:
        return False
    def normalized(value):
        value=str(value).strip().replace('\\','/')
        if re.match(r'^/[A-Za-z]/',value): value=value[1]+':'+value[2:]
        return value.rstrip('/').casefold()
    return normalized(match.group(1))==normalized(out)


def write_json(path, value):
    path = Path(path)
    temporary = path.with_suffix(path.suffix+'.tmp')
    temporary.write_text(json.dumps(value, indent=2)+'\n', encoding='utf-8')
    temporary.replace(path)


def fresh_evidence_dir(output,invocation):
    destination=Path(output)/('device-adapter-'+invocation)
    destination.mkdir(exist_ok=False)
    return destination


class Budget:
    def __init__(self, seconds):
        need(0 < seconds <= 3600, 'adapter timeout must be in (0,3600] seconds')
        self.end = time.monotonic()+seconds

    def remaining(self, reserve=0):
        result = self.end-time.monotonic()-reserve
        need(result > 0, 'adapter deadline exhausted')
        return result

    def wait_for(self, predicate, timeout, description):
        end = min(self.end, time.monotonic()+timeout)
        while time.monotonic() < end:
            result = predicate()
            if result:
                return result
            time.sleep(min(.1, max(.001, end-time.monotonic())))
        raise TimeoutError(description)


class AccountLocks:
    """Fair-ticket locks for extra accounts; inherited parent locks stay owned."""
    def __init__(self, directories, accounts, out, budget):
        self.directories = [Path(p).resolve() for p in directories]
        need(len(self.directories) == 2 and len(set(self.directories)) == 2,
             'both distinct account lock directories are required')
        self.accounts, self.out, self.budget = accounts, Path(out).resolve(), budget
        self.owned, self.quarantine = [], []
        self.acquired=False
        self.marker = f'device-adapter token={uuid.uuid4().hex} job={self.out} pid={os.getpid()} \n'

    def acquire(self):
        main = os.environ.get('MUOC_TEST_USER', '')
        for directory in self.directories:
            need(directory.is_dir(), 'configured lock directory absent')
        for account in sorted(self.accounts, key=lambda a:a['user'].casefold()):
            name = account['user']
            for directory in self.directories:
                hold, lock = directory/(name+'.owner-hold'), directory/(name+'.lock')
                if name.casefold() == main.casefold():
                    need(lock.is_file() and hold.is_file() and owns_job(lock.read_text(),self.out) and owns_job(hold.read_text(),self.out),
                         'parent main-account lock/quarantine is not owned by this invocation')
                    continue
                need(not hold.exists(), 'coordinator account is owner-held')
                queue = directory/(name+'.q')
                queue.mkdir(exist_ok=True)
                ticket = queue/(f'{time.time_ns()}-{os.getpid()}-{uuid.uuid4().hex}')
                ticket.write_text(self.marker)
                try:
                    def attempt():
                        need(not hold.exists(), 'account became owner-held while waiting')
                        tickets = sorted(p.name for p in queue.iterdir() if p.is_file())
                        if not tickets or tickets[0] != ticket.name:
                            return False
                        try:
                            with lock.open('x') as stream:
                                stream.write(self.marker)
                        except FileExistsError:
                            return False
                        self.owned.append(lock)
                        return True
                    self.budget.wait_for(attempt, 20, 'account lock acquisition timed out')
                finally:
                    ticket.unlink(missing_ok=True)
                need(not hold.exists(), 'account owner-held after acquisition')
        # A partially acquired account never gets launched. Quarantine is created
        # only after all locks succeed; every created marker survives an exception.
        for account in self.accounts:
            if account['user'].casefold() == main.casefold():
                continue
            holds = []
            for directory in self.directories:
                hold = directory/(account['user']+'.owner-hold')
                with hold.open('x') as stream:
                    stream.write(self.marker)
                holds.append(hold)
                self.quarantine.append((account['user'],hold))
        self.acquired=True

    def authorizes(self,account):
        need(self.acquired,'account lock acquisition was not complete')
        main=os.environ.get('MUOC_TEST_USER','')
        for directory in self.directories:
            lock=directory/(account['user']+'.lock');hold=directory/(account['user']+'.owner-hold')
            need(lock.is_file() and hold.is_file(),'account lock or quarantine disappeared before launch')
            if account['user'].casefold()==main.casefold():
                need(owns_job(lock.read_text(),self.out) and owns_job(hold.read_text(),self.out),
                     'parent account ownership changed before launch')
            else:
                need(lock.read_text()==self.marker and hold.read_text()==self.marker,
                     'extra account became owner-held before launch')

    def recovered(self, name, verified):
        release_quarantine([p for account,p in self.quarantine if account==name], self.marker, verified)

    def cleanup_accounts(self):
        if not self.acquired:
            return []
        eligible=[]
        for account in self.accounts:
            try:self.authorizes(account)
            except (OSError,ValueError):continue
            eligible.append(account)
        return eligible

    def close(self):
        for lock in reversed(self.owned):
            if lock.is_file() and lock.read_text() == self.marker:
                lock.unlink()


def resolve_accounts(config, four):
    entries = config.get('accounts', [])
    if not four:
        name = os.environ.get('MUOC_TEST_USER','')
        entries = [dict(user=name, password_env='MUOC_TEST_PASSWORD', staff=True,
                        affinity=config.get('affinity'))]
    resolved = []
    for entry in entries:
        account = dict(entry)
        if account.get('user_env'):
            account['user'] = os.environ.get(account['user_env'],'')
        resolved.append(account)
    return validate_accounts(resolved, four)


def immutable_file(spec):
    path = Path(spec['path']).resolve()
    need(path.is_file() and digest(path) == spec['sha256'].lower(), 'immutable input hash mismatch')
    return path


def inspect_build(build, expected_variant):
    root = Path(build['path']).resolve()
    exe, info = root/'muoc.exe', root/'build-info.txt'
    need(root.is_dir() and exe.is_file() and info.is_file(), 'immutable client artifact absent')
    text = info.read_text()
    need(bool(re.fullmatch(r'[0-9a-fA-F]{7,40}',build['commit'])) and build['commit'] in text,
         'build commit/provenance mismatch')
    need('MuocDevTools='+('false' if expected_variant=='nodev' else 'true') in text,
         'wrong MuocDevTools variant')
    if expected_variant in ('aot','nodev'):
        need('NativeAOT' in text or 'PublishAot=true' in text, 'NativeAOT artifact required')
    if expected_variant == 'jit':
        need('JIT' in text or 'PublishAot=false' in text, 'JIT provenance required')
    need(digest(exe) == build['sha256'].lower(), 'client executable hash mismatch')
    # Snapshot all supplied build files, including native libraries; never publish,
    # patch, copy profiles into, or use a writable client working directory here.
    snapshot = {p.relative_to(root).as_posix():digest(p) for p in root.rglob('*') if p.is_file()}
    return root, snapshot


def assert_unchanged(root, snapshot):
    now = {p.relative_to(root).as_posix():digest(p) for p in root.rglob('*') if p.is_file()}
    need(now == snapshot, 'immutable supplied artifact changed during invocation')


def verify_scene(path, timing):
    lines = path.read_text().splitlines()
    need(lines and lines[0] == 'say [setsaves false' and 'say [self res' in lines[:5],
         'scene must start with idempotent preflight and resurrection')
    need(lines[-1] == 'quit', 'scene must end in quit')
    need('devicefixture clear' in lines[:15], 'scene preflight must clear owned local fixtures')
    need(any('cantwalk false' in line for line in lines[:15]), 'scene preflight must reset cantwalk')
    if not timing:
        need(not any(re.match(r'(?:presentcap|loopidle) off|setting (?:present_at_display_rate|event_loop_idle_wait) false',line)
                     for line in lines), 'uncapped correctness scene')
    else:
        need(not any(re.match(r'setting (?:anim_freeze|effects_freeze) (?:on|true)',line) for line in lines),
             'frozen timing scene')
    need(not any('TestScene' in line for line in lines), 'server has no TestScene command')
    return lines


def validate_affinity(mask, timing=False):
    need(type(mask) is int and mask > 0, 'explicit positive CPU affinity mask required')
    need(not timing or mask & (mask-1) == 0, 'R05 timing requires exactly one CPU core')
    return mask


def pin_parent(mask):
    validate_affinity(mask)
    need(os.name == 'nt', 'client execution requires Windows')
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.GetCurrentProcess.restype = ctypes.c_void_p
    kernel.GetProcessAffinityMask.argtypes = [ctypes.c_void_p,ctypes.POINTER(ctypes.c_size_t),ctypes.POINTER(ctypes.c_size_t)]
    kernel.SetProcessAffinityMask.argtypes = [ctypes.c_void_p,ctypes.c_size_t]
    process, system = ctypes.c_size_t(), ctypes.c_size_t()
    handle = kernel.GetCurrentProcess()
    need(kernel.GetProcessAffinityMask(handle,ctypes.byref(process),ctypes.byref(system)), 'cannot read affinity')
    need(isinstance(mask,int) and mask > 0 and mask & system.value == mask, 'invalid configured CPU affinity')
    need(kernel.SetProcessAffinityMask(handle,mask), 'cannot pin client parent')
    return kernel, handle, process.value


class Client:
    def __init__(self, arm, account, build, pack, out, budget, base_settings, timing=False):
        self.arm, self.account, self.out = arm, account, Path(out)
        self.out.mkdir(parents=True,exist_ok=False)
        self.control = self.out/'control'
        self.control.mkdir()
        self.work = Path(tempfile.mkdtemp(prefix='cuo-device-adapter-'))
        self._owned_work=self.work.resolve(strict=True)
        self._temp_root=Path(tempfile.gettempdir()).resolve(strict=True)
        self.log_stream = None
        self.process = None
        self.started = time.monotonic()
        self.end = min(budget.end, self.started+float(arm['timeout']))
        self.timed_out = False
        self.password = os.environ.get(account['password_env'],'')
        try:
            settings = dict(base_settings)
            # These keys always win over any caller profile values.
            settings.update(username=account['user'],password=encrypt_password(self.password,os.environ.get('COMPUTERNAME','')),
                            pack=str(pack),saveaccount=False,autologin=True,login_music=False,plugins=[],
                            settings_version=2,fps=0,vsync=False,present_at_display_rate=not timing,
                            event_loop_idle_wait=not timing,world_renderer=arm.get('renderer','gpu'))
            settings.update(arm.get('settings',{}))
            need(settings['present_at_display_rate'] is (not timing) and
                 settings['event_loop_idle_wait'] is (not timing) and settings['fps']==0 and
                 settings['saveaccount'] is False and settings['autologin'] is True and
                 settings['password']==encrypt_password(self.password,os.environ.get('COMPUTERNAME','')) and
                 settings['username']==account['user'] and settings['pack']==str(pack) and settings['plugins']==[],
                 'unsafe profile override')
            write_json(self.work/'settings.json',settings)
            (self.work/'profiles').mkdir()
            env = {k:v for k,v in os.environ.items() if not k.upper().startswith(('MUOC_','DOTNET_'))
                   and 'PASSWORD' not in k.upper()}
            env.update(DOTNET_GCHeapHardLimit='0x200000000',MUOC_DIAG='0',MUOC_FPS='0')
            for key,value in arm.get('env',{}).items():
                need('PASSWORD' not in key.upper(), 'credentials cannot be in hook environment')
                env[key] = str(value).replace('{out}',str(self.out)).replace('{control}',str(self.control))
            env['MUOC_DEVICE_CONTROL_DIR']=str(self.control)
            if 'MUOC_NATIVE_ATTACHMENT_FAULT' in env:
                env['MUOC_NATIVE_ATTACHMENT_OUT']=str(self.out/'native-attachments.csv')
            if 'MUOC_GPU_PAGE_FAULT' in env:
                env['MUOC_GPU_PAGE_FAULT_OUT']=str(self.out/'page-faults.csv')
            if timing:
                need(not any(k.endswith('_CHECK') and v not in ('0','') for k,v in env.items()),
                     'checker in timing process')
                need(not any(k in env for k in ('MUOC_GPU_MIP_COPY_OUT','MUOC_TRANSITION_TELEMETRY')),
                     'readback/transition telemetry in routing timing process')
                env.update(MUOC_ANIM_FREEZE='0',MUOC_EFFECTS_FREEZE='0',DOTNET_TieredCompilation='0')
            else:
                env['MUOC_BENCH_SHOTS'] = str(self.out/'shots')
                (self.out/'shots').mkdir()
            args = [str(build/'muoc.exe'),'-settings',str(self.work/'settings.json'),'-profilespath',str(self.work/'profiles'),
                    '-skiploginscreen','-autologin','true','-saveaccount','false',
                    '-worldrenderer',arm.get('renderer','gpu'),'-fps','0','-vsync','false','-nomessagebox']
            if arm.get('mode','ecs') == 'ecs':
                scene = immutable_file(arm['scene'])
                verify_scene(scene,timing)
                args += ['-ecsdriver',str(scene),'-ecscheck','0']
            else:
                need(arm['mode']=='nodev', 'unknown client mode')
            self.log_stream = (self.work/'client.raw.log').open('w',encoding='utf-8')
            kernel, handle, previous = pin_parent(validate_affinity(account['affinity'], timing))
            try:
                self.process = subprocess.Popen(args,cwd=self.work,env=env,stdout=self.log_stream,
                                                stderr=subprocess.STDOUT)
            finally:
                need(kernel.SetProcessAffinityMask(handle,previous), 'cannot restore adapter affinity')
            # Child inherits the mask at creation. Also record what Windows sees.
            client_mask, system = ctypes.c_size_t(), ctypes.c_size_t()
            need(kernel.GetProcessAffinityMask(int(self.process._handle),ctypes.byref(client_mask),ctypes.byref(system)) and
                 client_mask.value == account['affinity'], 'client affinity did not match requested CPU mask')
            write_json(self.out/'launch.json',dict(arm=arm['id'],pid=self.process.pid,affinity=client_mask.value,
                       mode=arm.get('mode','ecs'),renderer=arm.get('renderer','gpu'),
                       capped=not timing,timeout=arm['timeout'],started_monotonic=self.started,
                       variant='nodev' if arm.get('mode')=='nodev' else ('jit' if arm['build']=='jit' else 'aot'),
                       native_fault=env.get('MUOC_NATIVE_ATTACHMENT_FAULT'),
                       page_fault=env.get('MUOC_GPU_PAGE_FAULT'),construction_failures=env.get('MUOC_GPU_CONSTRUCTION_FAILS'),
                       lru_page=arm.get('lru_page'),
                       scene_sha256=arm.get('scene',{}).get('sha256')))
        except BaseException:
            self.close()
            raise

    def poll(self):
        if self.process.poll() is None and time.monotonic() >= self.end:
            self.timed_out = True
            self.process.kill()
        return self.process.poll()

    def close(self):
        if self.process is not None and self.process.poll() is None:
            self.process.kill()
            try:
                self.process.wait(10)
            except subprocess.TimeoutExpired:
                raise RuntimeError('client failed to die after bounded kill')
        if self.log_stream is not None:
            self.log_stream.close()
        raw = self.work/'client.raw.log'
        if raw.is_file():
            text = raw.read_text(errors='replace')
            if self.password:
                text = text.replace(self.password,'***')
            (self.out/'client.log').write_text(text,encoding='utf-8')
        if self.process is not None:
            write_json(self.out/'status.json',dict(pid=self.process.pid,rc=self.process.returncode,
                       timed_out=self.timed_out,seconds=time.monotonic()-self.started))
        target=self.work.resolve(strict=True)
        need(target==self._owned_work and target.parent==self._temp_root and
             target.name.startswith('cuo-device-adapter-') and not self.work.is_symlink() and
             not self.work.is_junction(),'refusing to remove a replaced/outside throwaway profile directory')
        shutil.rmtree(target)

    def successful(self):
        expected=self.arm.get('expected_exit_codes',[0])
        need(expected and set(expected)<=set((0,0xDEAD,0xDEAF)), 'unsupported expected client exit code')
        need(self.process.returncode in expected and not self.timed_out, 'client failed or timed out')
        log = (self.out/'client.log').read_text(errors='replace')
        if self.process.returncode==0xDEAD:
            need('device-lost' in self.arm.get('env',{}).get('MUOC_NATIVE_ATTACHMENT_FAULT','') and
                 'GPU device lost (FNA3D):' in log and 'exit code 0xDEAD' in log,
                 'expected native fatal device loss was not observed')
            return
        if self.process.returncode==0xDEAF:
            need('World renderer setup failed:' in log and 'exit code 0xDEAF' in log,
                 'expected forced world-setup termination absent')
            return
        need('[ECS] driver> quit' in log, 'client did not finish ECS scene')
        need(not re.search(r'Unhandled|FATAL|unknown command|not a valid command|no such settings.json key|device adapter.*timed out',log,re.I),
             'client/driver diagnostic failure')


class MemorySampler:
    """Process CPU bytes and Windows GPU Process Memory performance counters."""
    def __init__(self):
        import ctypes.wintypes as wt
        need(os.name=='nt','OS memory sampling requires Windows')
        self.kernel = ctypes.WinDLL('kernel32',use_last_error=True)
        self.psapi = ctypes.WinDLL('psapi',use_last_error=True)
        self.pdh = ctypes.WinDLL('pdh',use_last_error=True)
        for function in ('PdhOpenQueryW','PdhAddEnglishCounterW','PdhCollectQueryData',
                         'PdhGetFormattedCounterValue','PdhCloseQuery','PdhExpandWildCardPathW'):
            getattr(self.pdh,function).restype=wt.DWORD
        self.kernel.OpenProcess.argtypes = [wt.DWORD,wt.BOOL,wt.DWORD]
        self.kernel.OpenProcess.restype = wt.HANDLE
        self.kernel.CloseHandle.argtypes = [wt.HANDLE]
        self.psapi.GetProcessMemoryInfo.argtypes = [wt.HANDLE,ctypes.c_void_p,wt.DWORD]
        self.pdh.PdhOpenQueryW.argtypes = [ctypes.c_wchar_p,ctypes.c_size_t,ctypes.POINTER(wt.HANDLE)]
        self.pdh.PdhAddEnglishCounterW.argtypes = [wt.HANDLE,ctypes.c_wchar_p,ctypes.c_size_t,ctypes.POINTER(wt.HANDLE)]
        self.pdh.PdhCollectQueryData.argtypes = [wt.HANDLE]
        self.pdh.PdhGetFormattedCounterValue.argtypes = [wt.HANDLE,wt.DWORD,ctypes.c_void_p,ctypes.c_void_p]
        self.pdh.PdhCloseQuery.argtypes = [wt.HANDLE]
        self.pdh.PdhExpandWildCardPathW.argtypes = [ctypes.c_wchar_p,ctypes.c_wchar_p,ctypes.c_void_p,ctypes.POINTER(wt.DWORD),wt.DWORD]
        class Counters(ctypes.Structure):
            _fields_ = [('cb',wt.DWORD),('PageFaultCount',wt.DWORD)] + [(n,ctypes.c_size_t) for n in
                ('PeakWorkingSetSize','WorkingSetSize','QuotaPeakPagedPoolUsage','QuotaPagedPoolUsage',
                 'QuotaPeakNonPagedPoolUsage','QuotaNonPagedPoolUsage','PagefileUsage','PeakPagefileUsage','PrivateUsage')]
        class Value(ctypes.Structure):
            _fields_ = [('status',wt.DWORD),('value',ctypes.c_longlong)]
        self.Counters, self.Value, self.wt = Counters, Value, wt

    def gpu_counter(self,pid,field):
        wildcard = '\\GPU Process Memory(pid_'+str(pid)+'_*)\\'+field
        size = self.wt.DWORD()
        status = self.pdh.PdhExpandWildCardPathW(None,wildcard,None,ctypes.byref(size),0)
        need(size.value>1 and status in (0,0x800007D2), 'GPU memory counter absent (never substitute zero)')
        buf = ctypes.create_unicode_buffer(size.value)
        need(self.pdh.PdhExpandWildCardPathW(None,wildcard,buf,ctypes.byref(size),0)==0,
             'GPU memory counter expansion failed')
        paths = [p for p in buf[:].split('\0') if p]
        need(paths,'no GPU process counter instances')
        query = self.wt.HANDLE()
        need(self.pdh.PdhOpenQueryW(None,0,ctypes.byref(query))==0,'GPU counter query failed')
        try:
            counters = []
            for path in paths:
                counter = self.wt.HANDLE()
                need(self.pdh.PdhAddEnglishCounterW(query,path,0,ctypes.byref(counter))==0,
                     'GPU memory counter unavailable')
                counters.append(counter)
            need(self.pdh.PdhCollectQueryData(query)==0,'GPU counter collection failed')
            total = 0
            for counter in counters:
                value = self.Value()
                need(self.pdh.PdhGetFormattedCounterValue(counter,0x400,None,ctypes.byref(value))==0 and
                     value.status in (0,1),'GPU memory counter invalid')
                total += value.value
            return total
        finally:
            self.pdh.PdhCloseQuery(query)

    def sample(self,pid):
        handle = self.kernel.OpenProcess(0x410,False,pid)
        need(bool(handle),'cannot inspect live client process')
        try:
            values = self.Counters()
            values.cb = ctypes.sizeof(values)
            need(self.psapi.GetProcessMemoryInfo(handle,ctypes.byref(values),values.cb), 'CPU memory query failed')
            return dict(working_set_bytes=values.WorkingSetSize,private_bytes=values.PrivateUsage,
                        gpu_dedicated_bytes=self.gpu_counter(pid,'Dedicated Usage'),
                        gpu_shared_bytes=self.gpu_counter(pid,'Shared Usage'))
        finally:
            self.kernel.CloseHandle(handle)


def close_clients(clients):
    errors=[]
    for client in clients:
        try:
            client.close()
        except BaseException as exc:
            errors.append(type(exc).__name__+': '+str(exc))
    if errors:
        raise RuntimeError('client cleanup failures: '+'; '.join(errors))


def memory_phase_ready(client,phase):
    path=client.out/'transitions.csv'
    if not path.is_file(): return False
    rows=CHECKS['read_rows'](path)
    if not rows:return False
    row=rows[-1]
    if None in row.values():return False
    renderer=row['effective_renderer'].lower()
    complete=row.get('world_complete')=='1'
    if phase=='fallback':return renderer in ('legacy','compatibility') and complete
    if renderer!='gpu' or not complete or row.get('missing')!='0':return False
    if phase=='replacement':
        return int(row['layer_new'])>int(client.arm['env']['MUOC_GPU_ART_START_LAYERS']) and int(row['demand'])>=12
    return True


def run_group(arms, accounts, builds, pack, out, budget, config, memory=False):
    clients = []
    memory_file = None
    try:
        for index,arm in enumerate(arms):
            arm=dict(arm,env=dict(arm.get('env',{})))
            if memory:
                arm['env'].update(MUOC_DEVICE_PAUSE=','.join(MEMORY_PHASES),
                                  MUOC_DEVICE_PAUSE_TIMEOUT_MS='30000')
            account = accounts[index] if len(accounts)>1 else accounts[0]
            if callable(config.get('authorize_account')):config['authorize_account'](account)
            clients.append(Client(arm,account,builds[arm['build']][0],pack,out/arm['id'],budget,
                                  config['settings'],timing=arm.get('timing',False)))
        stages = list(MEMORY_PHASES) if memory else list(config.get('barriers',[]))
        pending = [(stage,1) for stage in stages]
        sampler = MemorySampler() if memory else None
        writer, phase, sample_index = None, 'starting', 0
        if memory:
            memory_file = (out/'memory.csv').open('w',newline='')
            writer = csv.DictWriter(memory_file,fieldnames=('sample','monotonic_ns','phase','pid',
                 'working_set_bytes','private_bytes','gpu_dedicated_bytes','gpu_shared_bytes'))
            writer.writeheader()
        while any(client.poll() is None for client in clients):
            budget.remaining()
            if callable(config.get('authorize_account')):
                for client in clients:config['authorize_account'](client.account)
            for stage,sequence in pending[:]:
                ready = [client.control/f'{stage}.{sequence}.ready' for client in clients]
                if all(path.is_file() for path in ready) and (not memory or all(memory_phase_ready(client,stage) for client in clients)):
                    phase = stage
                    if memory:
                        need(all(client.poll() is None for client in clients), 'four-client overlap lost at barrier')
                        now = time.monotonic_ns()
                        for client in clients:
                            writer.writerow(dict(sample=sample_index,monotonic_ns=now,phase=phase,
                                                 pid=client.process.pid,**sampler.sample(client.process.pid)))
                        sample_index += 1
                        memory_file.flush()
                    for client in clients:
                        release = client.control/f'{stage}.{sequence}.release'
                        with release.open('x') as stream:
                            stream.write('release\n')
                    pending.remove((stage,sequence))
            if not memory:
                for client in clients:
                    policy=client.arm.get('release_policy')
                    raw=(client.work/'client.raw.log').read_text(errors='replace')
                    for ready in client.control.glob('*.ready'):
                        release=ready.with_suffix('.release')
                        if release.exists():
                            continue
                        stage=ready.name.rsplit('.',2)[0]
                        if policy=='resize':
                            if stage=='before-resize' and not list(client.control.glob('candidate-ready.*.ready')):
                                continue
                            if stage=='candidate-ready' and '[ECS] driver> winsize 1280x720' not in raw:
                                continue
                        if policy=='lower-tier':
                            if stage=='before-tier' and not list(client.control.glob('retry-admitted.*.ready')):
                                continue
                            if stage=='retry-admitted' and '[ECS] driver> setting quality low' not in raw:
                                continue
                        if policy=='equipment':
                            if stage=='before-equipment' and not list(client.control.glob('retry-admitted.*.ready')):
                                continue
                            events=client.out/'events.csv'
                            if stage=='retry-admitted' and (not events.is_file() or 'equipment-mutated' not in events.read_text()):
                                continue
                            if stage=='after-equipment' and '[art-starvation] GPU retry committed a complete world/light frame' not in raw:
                                continue
                        with (out/'barrier-observations.jsonl').open('a') as stream:
                            stream.write(json.dumps(dict(client=client.arm['id'],stage=stage,
                                ready=ready.relative_to(out).as_posix(),monotonic_ns=time.monotonic_ns(),
                                release_policy=policy,ready_sha256=digest(ready),
                                ready_ticks=int(ready.read_text().split(',')[2])))+'\n')
                        if stage=='before-page-fault':
                            arm_file=client.control/'page-fault.arm'
                            if not arm_file.exists():
                                with arm_file.open('x') as stream:stream.write('armed after observed cold-fault barrier\n')
                        with release.open('x') as stream:
                            stream.write('release\n')
            # Fence files are proof that an actual signalled fence was held by
            # the client hook. Observe and record each before releasing it.
            for client in clients:
                for held in client.out.rglob('retire-*.held'):
                    release = held.with_suffix('.release')
                    if not release.exists():
                        with (out/'fence-observations.jsonl').open('a') as stream:
                            stream.write(json.dumps(dict(client=client.arm['id'],
                                held=str(held.relative_to(out)),monotonic_ns=time.monotonic_ns(),
                                held_sha256=digest(held)))+'\n')
                        release.write_text('release\n')
            if memory and phase != 'starting' and all(client.poll() is None for client in clients):
                now = time.monotonic_ns()
                for client in clients:
                    writer.writerow(dict(sample=sample_index,monotonic_ns=now,phase=phase,
                                         pid=client.process.pid,**sampler.sample(client.process.pid)))
                sample_index += 1
                memory_file.flush()
            time.sleep(min(.1,budget.remaining()))
        need(not pending,'required deterministic barriers never reached: '+','.join(p[0] for p in pending))
    finally:
        if memory_file:
            memory_file.close()
        close_clients(clients)
    for client in clients:
        client.successful()
    return clients


def run_nodev(arm,account,build,pack,out,budget,config):
    """Owner-supplied immutable external server/control tool, never ECS/DevBench.

    Helper receives only pid/output/deadline on its command line. It must capture
    the actual nodev window, obtain actual server replies, and close it normally.
    Its exit or a Boolean report is not accepted as device evidence by itself.
    """
    helper=immutable_file(config['nodev_external'])
    if callable(config.get('authorize_account')):config['authorize_account'](account)
    client=Client(arm,account,build,pack,out/arm['id'],budget,config['settings'])
    process=None
    started=time.monotonic()
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('MUOC_','DOTNET_')) and 'PASSWORD' not in k.upper()}
    for key in config.get('nodev_external_env',[]):
        need(key in os.environ,'external nodev control credential environment missing')
        env[key]=os.environ[key]
    try:
        with (client.work/'external-control.raw.log').open('w') as log:
            process=subprocess.Popen([sys.executable,'-I',str(helper),'--pid',str(client.process.pid),
                '--out',str(client.out),'--timeout',str(min(arm['timeout']-10,budget.remaining()-10))],
                env=env,stdout=log,stderr=subprocess.STDOUT)
            try:
                helper_deadline=min(client.end-5,budget.end-5)
                while process.poll() is None:
                    if callable(config.get('authorize_account')):config['authorize_account'](account)
                    if time.monotonic()>=helper_deadline:raise subprocess.TimeoutExpired('nodev external control',arm['timeout'])
                    client.poll()
                    time.sleep(.1)
                external_rc=process.returncode
            except subprocess.TimeoutExpired:
                process.kill(); process.wait(10)
                raise TimeoutError('external nodev input/capture helper exceeded its cap')
        need(external_rc==0,'external nodev control failed')
        budget.wait_for(lambda:client.poll() is not None,5,'external tool did not close nodev client')
        need(client.process.returncode==0 and not client.timed_out,'nodev startup/safety did not exit normally')
        report=json.loads((client.out/'external-captures.json').read_text())
        metadata=[]
        for capture in report['captures']:
            record=dict(capture)
            record['file']=CHECKS['inside'](client.out,capture['file']).relative_to(out).as_posix()
            metadata.append(record)
        captures=[record['file'] for record in metadata]
        trace=CHECKS['inside'](client.out,report['server_trace']).relative_to(out).as_posix()
        trace_data=json.loads((out/trace).read_text())
        for event in trace_data.get('events',[]):
            event['raw_file']=CHECKS['inside'](client.out,event['raw_file']).relative_to(out).as_posix()
        write_json(out/trace,trace_data)
        write_json(out/'nodev-status.json',dict(pid=client.process.pid,rc=client.process.returncode,
            timed_out=False,external_input_rc=external_rc,capture_count=len(captures),captures=captures,
            capture_metadata=metadata,server_trace=trace,log=(client.out/'client.log').relative_to(out).as_posix(),
            started_monotonic_ns=int(client.started*1e9),ended_monotonic_ns=time.monotonic_ns(),seconds=time.monotonic()-started))
    finally:
        raw=client.work/'external-control.raw.log'
        try:
            if process and process.poll() is None:
                process.kill(); process.wait(10)
        finally:
            try:
                if raw.is_file():
                    text=raw.read_text(errors='replace')
                    for secret in [client.password]+[env[key] for key in config.get('nodev_external_env',[])]:
                        if secret: text=text.replace(secret,'***')
                    (client.out/'external-control.log').write_text(text)
            finally:
                try:raw.unlink(missing_ok=True)
                finally:client.close()


def verify_recovery(client, recovery):
    status = json.loads((client.out/'status.json').read_text())
    result = recovery['verify_tail']((client.out/'client.log').read_text(errors='replace'))
    write_json(client.out/'recovery-verified.json',result)
    return status['rc']==0 and not status['timed_out'] and result['passed'] is True


def recovery_arm(recovery, out, build, label):
    scene = out/(label+'.txt')
    # Full, invocation-bracketed server reply checks from the current prepared
    # recovery module; local fixture cleanup is idempotent and first.
    lines = recovery['scene']()
    lines.insert(2,'devicefixture clear')
    lines.insert(3,'say [self set cantwalk false')
    scene.write_text('\n'.join(lines)+'\n')
    return dict(id=label,build=build,timeout=140,renderer='legacy',env={'MUOC_DEVICE_FIXTURES':'1'},
                scene=dict(path=str(scene),sha256=digest(scene)))


def prepare(job, artifacts, scene_dir=None, credentials=True):
    config = dict(artifacts['device_adapters'])
    config.update(config.get('jobs',{}).get(job,{}))
    config['job'] = job
    pack = current_pack(config['pack_root'])
    need(config.get('pack_files'), 'immutable pack file hashes are required')
    pack_snapshot = {}
    for name,expected in config['pack_files'].items():
        path = CHECKS['inside'](pack,name)
        need(path.is_file() and digest(path)==expected.lower(), 'CURRENT pack provenance mismatch')
        pack_snapshot[name] = expected.lower()
    accounts = resolve_accounts(config,job=='R03')
    for account in accounts:
        need(account.get('password_env') and (not credentials or os.environ.get(account['password_env'])), 'account credential environment missing')
        validate_affinity(account.get('affinity'), timing=job=='R05')
    runs = config.get('runs',[])
    if not runs:
        need(scene_dir is not None,'offline validation needs a temporary scene directory')
        planner=runpy.run_path(str(HERE/'adapter_plans.py'))
        runs=planner['prepare_runs'](job,pack,scene_dir,config)
    need(runs, 'reviewed immutable ECS scenes for this adapter are required')
    ids = [arm['id'] for arm in runs]
    need(len(set(ids))==len(ids) and all(re.fullmatch(r'[a-z0-9][a-z0-9-]*',x) for x in ids),
         'run ids must be unique safe folder names')
    builds = {}
    for arm in runs:
        key = arm['build']
        expected = 'nodev' if arm.get('mode')=='nodev' else ('jit' if key=='jit' else 'aot')
        if key not in builds:
            builds[key] = inspect_build(artifacts['builds'][key],expected)
        need(0<float(arm['timeout'])<=1200,'client timeout must be in (0,1200] seconds')
        need(arm.get('timing',False) is (job=='R05'),'only actual R05 workload arms may run uncapped')
        if arm.get('mode','ecs')=='ecs':
            verify_scene(immutable_file(arm['scene']),job=='R05')
    recovery_path = immutable_file(config['recovery'])
    recovery = runpy.run_path(str(recovery_path))
    need(callable(recovery.get('scene')) and callable(recovery.get('verify_tail')), 'cleanup verifier interface missing')
    if job=='R03': immutable_file(config['nodev_external'])
    return config,pack,pack_snapshot,accounts,runs,builds,recovery


def execute_job(job,args):
    output = Path(args.out).resolve()
    root_output=output
    output.mkdir(parents=True,exist_ok=True)
    # Reusing an output directory could turn an interrupted run's files into a
    # successful current invocation. Only wrapper files may predate the adapter.
    forbidden = ('evidence.json','adapter-invocation.json','memory.csv')
    need(not any((output/name).exists() for name in forbidden), 'adapter output was already used')
    evidence = {name:dict(passed=False,status='BLOCKED',artifacts=[],measurements={}) for name in JOBS[job]}
    write_json(output/'evidence.json',evidence)
    invocation = uuid.uuid4().hex
    output=fresh_evidence_dir(output,invocation)
    write_json(root_output/'adapter-invocation.json',dict(job=job,invocation=invocation,started_monotonic_ns=time.monotonic_ns(),
                                                      evidence_directory=output.name))
    locks, clients, prepared = None, [], None
    failures = []
    budget = Budget(args.timeout)
    try:
        need(os.environ.get('BATCH1126_RUNNER_LOCKED')=='1' and os.environ.get('JOB_DIR') and
             Path(os.environ['JOB_DIR']).resolve()==root_output, 'use reserved wrapper under the bench job runner')
        need(not os.environ.get('MUOC_LANE'), 'reserved adapters require shared bench resource')
        artifacts = json.loads(Path(args.artifacts).read_text())
        prepared = prepare(job,artifacts,output/'generated-scenes')
        config,pack,pack_snapshot,accounts,runs,builds,recovery = prepared
        # Main and scene locks belong to common.sh. Never acquire or release them.
        locks = AccountLocks(config['lock_directories'],accounts,root_output,budget)
        inherited = Path(config['lock_directories'][0])
        for scene in ('largescene','benchfx'):
            text = (inherited/(scene+'.lock')).read_text()
            need(owns_job(text,root_output), 'shared scene lock not held by parent')
        locks.acquire()
        config['authorize_account']=locks.authorizes
        new_build = config.get('recovery_build','new')
        if new_build not in builds:
            builds[new_build]=inspect_build(artifacts['builds'][new_build],'aot')
        # Reserve cleanup for every acquired account, including timeouts and
        # failures. Insufficient budgets fail before any launch.
        recovery_seconds=155
        needed=sum(float(run['timeout']) for run in runs if not run.get('memory_group'))
        if job=='R03':
            need(len([r for r in runs if r.get('memory_group')])==4,'R03 needs exactly four synchronized memory arms')
            needed+=max(float(r['timeout']) for r in runs if r.get('memory_group'))
        need(needed+140+recovery_seconds <= budget.remaining(), 'declared arms/preflight/cleanup exceed adapter timeout')
        work_budget=Budget(budget.remaining()-recovery_seconds)
        preflight = recovery_arm(recovery,output,new_build,'preflight')
        preclient = run_group([preflight],[accounts[0]],builds,pack,output,work_budget,
                              dict(config,job='cleanup',barriers=[]))[0]
        need(verify_recovery(preclient,recovery),'idempotent preflight failed; quarantine retained')
        if job=='R03':
            memory_runs=[run for run in runs if run.get('memory_group')]
            run_group(memory_runs,accounts,builds,pack,output,work_budget,config,memory=True)
        for arm in runs:
            if arm.get('memory_group'):
                continue
            if arm.get('mode')=='nodev':
                run_nodev(arm,accounts[0],builds[arm['build']][0],pack,output,work_budget,config)
            else:
                run_group([arm],[accounts[0]],builds,pack,output,work_budget,config)
    except (OSError,ValueError,KeyError,RuntimeError,TimeoutError) as exc:
        failures.append(type(exc).__name__+': '+str(exc))
    finally:
        if prepared and locks and locks.acquired and locks.quarantine:
            config,pack,pack_snapshot,accounts,runs,builds,recovery = prepared
            try:
                need(budget.remaining()>141,'cleanup reserve exhausted')
                eligible=locks.cleanup_accounts()
                need(eligible,'account ownership changed; no cleanup account remains authorized')
                if len(eligible)!=len(accounts):failures.append('foreign-held account skipped; owned cleanup quarantine retained')
                cleanup_arms=[recovery_arm(recovery,output,config.get('recovery_build','new'),f'cleanup-{index}')
                              for index in range(len(eligible))]
                cleanup_clients=run_group(cleanup_arms,eligible,builds,pack,output,budget,dict(config,job='cleanup',barriers=[]))
                for account,client in zip(eligible,cleanup_clients):
                    verified=verify_recovery(client,recovery)
                    locks.recovered(account['user'],verified)
                    need(verified,'account cleanup verification failed')
            except (OSError,ValueError,KeyError,RuntimeError,TimeoutError) as exc:
                failures.append('cleanup quarantine retained: '+type(exc).__name__+': '+str(exc))
        if locks:
            locks.close()
    if prepared:
        config,pack,pack_snapshot,accounts,runs,builds,recovery = prepared
        try:
            for root,snapshot in builds.values():
                assert_unchanged(root,snapshot)
            need(current_pack(config['pack_root'])==pack,'CURRENT changed during device run')
            need(all(digest(CHECKS['inside'](pack,name))==expected for name,expected in pack_snapshot.items()),
                 'immutable pack changed during invocation')
        except (OSError,ValueError) as exc:
            failures.append(str(exc))
        context=dict(config,pack=str(pack))
        for name in evidence:
            try:
                measurements=CHECKS['validate_requirement'](name,output,context)
                need(not failures,'execution/preflight/cleanup/provenance failed')
                files=[p.relative_to(root_output).as_posix() for p in output.rglob('*') if p.is_file() and p.stat().st_size>0 and
                       p.name not in ('evidence.json','adapter-invocation.json')]
                need(files,'no concrete invocation artifacts')
                evidence[name]=dict(passed=True,status='passed',artifacts=files,measurements=measurements)
            except (OSError,ValueError,KeyError,RuntimeError) as exc:
                evidence[name]['status']='UNVERIFIED: '+str(exc)
    for entry in evidence.values():
        entry['failures']=failures
        if not entry['passed']:
            entry['artifacts']=[p.relative_to(root_output).as_posix() for p in output.rglob('*') if p.is_file() and p.stat().st_size>0]
    write_json(root_output/'evidence.json',evidence)
    return 0 if all(entry['passed'] for entry in evidence.values()) else 1


def main(job):
    parser=argparse.ArgumentParser(description='Prepared-only '+job+' device adapter')
    parser.add_argument('--artifacts')
    parser.add_argument('--out')
    parser.add_argument('--timeout',type=float,default=600)
    parser.add_argument('--requirements')
    parser.add_argument('--self-test',action='store_true')
    args=parser.parse_args()
    if args.self_test:
        if args.artifacts:
            with tempfile.TemporaryDirectory(prefix='cuo-device-validation-') as scenes:
                prepare(job,json.loads(Path(args.artifacts).read_text()),Path(scenes),credentials=False)
        result=subprocess.run([sys.executable,'-I',str(HERE/'test_adapters.py')],timeout=60,check=False)
        return result.returncode
    need(args.artifacts and args.out and args.requirements,'Adapter CLI requires artifacts/out/requirements')
    need(tuple(args.requirements.split(','))==JOBS[job], 'requirements must exactly match reserved job')
    return execute_job(job,args)
