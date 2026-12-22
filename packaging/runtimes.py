"""Package pinned runtime inputs and install them into a clean dotnet publish."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NATIVE = ROOT / 'LuaSTGEditorAva/NativeDebug'
DEPS = ROOT / 'dependencies'
WIN = ROOT / 'packaging/windows'
sys.dont_write_bytecode = True
sys.path.insert(0, str(NATIVE))
from prepare import HOOKS
from lite import build_lite

SHARED = 'thlib-resources.zip'
MAC = 'luastg-x-metal-arm64.zip'
WIN_CORE = 'sub-win-x64.zip'
WIN_LIB = 'aex-thlib.zip'
WIN_PLUGINS = 'aex-plugins.zip'


def digest(path):
    with path.open('rb') as f:
        return sha256(f.read()).hexdigest()


def archive(source, out, base):
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for p in sorted(source.rglob('*')):
            if p.name == '.DS_Store' or p.name.startswith('._'):
                continue
            if p.is_symlink():
                raise ValueError('Unexpected symlink ' + str(p))
            if p.is_file():
                z.write(p, p.relative_to(base).as_posix())


def unpack(name, dest):
    path = DEPS / name
    checksums = json.loads((DEPS / 'sha256.json').read_text())
    if not path.is_file() or digest(path) != checksums[name]:
        raise RuntimeError('Missing or damaged dependency: ' + name)
    with zipfile.ZipFile(path) as z:
        z.extractall(dest)
        if sys.platform != 'win32':
            for item in z.infolist():
                if (item.external_attr >> 16) & 0o111:
                    (dest / item.filename).chmod(0o755)


def assemble_mac(app):
    contents = app / 'Contents'
    helper = contents / 'Helpers/LuaSTG Native Debug.app'
    resources = helper / 'Contents/Resources'
    unpack(MAC, helper)
    unpack(SHARED, resources / 'classic')
    game = resources / 'game'
    for script, target in HOOKS.items():
        shutil.copyfile(NATIVE / script, game / 'macos' / target)
    shutil.copyfile(NATIVE / 'lite_root.lua', game / 'mod/root.lua')
    boot = game / 'android/main.lua'
    anchor = '    GameInit()\n'
    text = boot.read_text(encoding='utf-8')
    if text.count(anchor) != 1:
        raise RuntimeError('Unexpected Mac startup script')
    boot.write_text(text.replace(anchor, anchor + "    load('game/macos/editor_debug.lua').install()\n"), encoding='utf-8')
    subprocess.run(['codesign', '--force', '--deep', '--sign', '-', str(helper)], check=True)
    subprocess.run(['codesign', '--verify', '--deep', '--strict', str(helper)], check=True)


def assemble_windows(app):
    game = app / 'Sub'
    for name in (WIN_CORE, WIN_LIB, WIN_PLUGINS):
        unpack(name, game)
    unpack(SHARED, game / 'packages/thlib-resources')
    (game / 'ava').mkdir(exist_ok=True)
    for source in (NATIVE / 'timeline.lua', NATIVE / 'parameters.lua', WIN / 'root.lua', WIN / 'wine.lua'):
        shutil.copyfile(source, game / 'ava' / source.name)
    plugins = [dict(enable=True, name=k, directory_mode=True, path='plugins/' + k + '/')
               for k in ('PlayerExtensions', 'StageBackgroundExtensions')]
    (game / 'plugins/plugins.json').write_text(json.dumps(plugins, indent=2), encoding='utf-8')
    config = dict(application=dict(single_instance=False),
                  graphics_system=dict(allow_software_device=True),
                  file_system=dict(user='userdata/'),
                  logging=dict(file=dict(enable=True, path='engine.log'), rolling_file=dict(enable=False)))
    (game / 'config.json').write_text(json.dumps(config, indent=2), encoding='utf-8')
    launch = (game / 'launch').read_text(encoding='utf-8')
    anchor = "if setting.mod ~= 'launcher' then"
    if launch.count(anchor) != 1:
        raise RuntimeError('Unexpected Sub startup script')
    launch = launch.replace(anchor, """if setting.avaPreview and setting.mod=='__ava_preview' then
    lstg.FileManager.AddSearchPath('ava/')
    lstg.FileManager.AddSearchPath('NativeDebug/current/project/')
elseif setting.mod ~= 'launcher' then""")
    launch += "\nif setting.avaPreview and setting.mod=='__ava_preview' then dofile('ava/wine.lua') end\n"
    (game / 'launch').write_text(launch, encoding='utf-8')
    shutil.copyfile(ROOT / 'LICENSE', app / 'LICENSE-Editor.txt')
    shutil.copyfile(WIN / 'README.txt', app / '使用说明.txt')
    shutil.rmtree(app / 'NativeDebug')


def publish_windows():
    output = ROOT / 'artifacts/windows'
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as temp:
        work = Path(temp)
        app = work / 'LuaSTG-Editor-Ava-Sub-win-x64'
        subprocess.run(['dotnet', 'publish', str(ROOT / 'LuaSTGEditorAva/LuaSTGEditorAva.csproj'),
                        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
                        '-p:PublishTrimmed=false', '-p:PublishSingleFile=false',
                        '--artifacts-path', str(work / 'obj'), '-o', str(app)], check=True)
        assemble_windows(app)
        package = app.with_suffix('.zip')
        archive(app, package, work)
        print('Built', package.replace(output / package.name))


def freeze(args):
    """Maintainers only. Build the minimal inputs from pristine upstream distributions."""
    aex, sub, zlib, source = (p.resolve() for p in (args.aex, args.sub, args.zlib, args.mac))
    classic = aex / 'packages/thlib-resources'
    DEPS.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        mac = work / 'mac'
        build_lite(source, mac, classic)
        contents = mac / 'Contents'
        game = contents / 'Resources/game'
        shutil.copyfile(aex / 'packages/thlib-scripts/THlib/editor.lua', game / 'macos/editor_support.lua')
        shutil.copyfile(aex.parent / 'doc/LICENSE', contents / 'Resources/licenses/AEX.txt')
        (game / 'mod/root.lua').unlink()  # always installed from the current checkout
        exe = contents / 'MacOS/LuaSTGNativeDebug'
        (contents / 'MacOS/BossRushHD').rename(exe)
        # Strip the original signature from the staging copy. Replace absolute build
        # roots in diagnostic strings without changing any Mach-O offsets.
        subprocess.run(['codesign', '--remove-signature', str(exe)], check=True)
        program = exe.read_bytes()
        origin = os.fsencode(str(source.parents[2]) + '/')
        if len(origin) > len(b'/build/'):
            program = program.replace(origin, b'/build/'.ljust(len(origin), b'/'))
        if b'/Users/' + os.fsencode(Path.home().name) + b'/' in program:
            raise ValueError('Build paths still present in executable')
        exe.write_bytes(program)
        info = plistlib.loads((source / 'Contents/Info.plist').read_bytes())
        info.update(CFBundleExecutable='LuaSTGNativeDebug', CFBundleName='LuaSTG Native Debug',
                    CFBundleDisplayName='LuaSTG Native Debug', CFBundleIdentifier='org.luastg.editor.ava.preview')
        (contents / 'Info.plist').write_bytes(plistlib.dumps(info))
        archive(mac, work / MAC, mac)
        archive(classic, work / SHARED, classic)
        win = work / 'win'
        win.mkdir()
        for name in ('LuaSTGSub.exe', 'd3dcompiler_47.dll', 'xaudio2_9redist.dll'):
            shutil.copyfile(sub / name, win / name)
        shutil.copytree(sub / 'license', win / 'license')
        shutil.copyfile(zlib / 'LICENSE', win / 'license/zlib.txt')
        shutil.copyfile(aex.parent / 'doc/LICENSE', win / 'license/AEX.txt')
        files = [str(zlib / (s + '.c')) for s in ('adler32', 'crc32', 'compress', 'deflate', 'trees', 'zutil')]
        subprocess.run(['x86_64-w64-mingw32-gcc', '-shared', '-O2', '-static-libgcc',
                        '-o', str(win / 'ava-zlib.dll'), *files, '-Wl,--export-all-symbols'], check=True)
        archive(win, work / WIN_CORE, win)
        libs = work / 'libs'
        for name in ('luasocket', 'thlib-scripts'):
            shutil.copytree(aex / 'packages' / name, libs / 'packages' / name)
        shutil.copyfile(aex / 'launch', libs / 'launch')
        archive(libs, work / WIN_LIB, libs)
        plugins = work / 'plugins'
        for name in ('PlayerExtensions', 'StageBackgroundExtensions'):
            shutil.copytree(aex / 'plugins' / name, plugins / name)
        archive(plugins, work / WIN_PLUGINS, work)
        checksums = {}
        for path in sorted(work.glob('*.zip')):
            checksums[path.name] = digest(path)
            shutil.copyfile(path, DEPS / path.name)
            print(path.name, path.stat().st_size)
        (DEPS / 'sha256.json').write_text(json.dumps(checksums, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='action', required=True)
    commands.add_parser('windows')
    commands.add_parser('macos').add_argument('app', type=Path)
    update = commands.add_parser('freeze')
    for k in ('mac', 'aex', 'sub', 'zlib'):
        update.add_argument('--' + k, type=Path, required=True)
    args = parser.parse_args()
    if args.action == 'macos':
        assemble_mac(args.app)
    elif args.action == 'windows':
        publish_windows()
    else:
        freeze(args)
