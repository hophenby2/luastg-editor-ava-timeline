#!/usr/bin/env python3
"""用 Boss Rush HD 已构建的 LuaSTG-x / Metal 应用准备独立的编辑器预览。"""
import argparse
import hashlib
import json
import plistlib
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True  # 不向已签名的编辑器应用写入 __pycache__
from lite import CLASSIC_FILES, build_lite, clone


HERE = Path(__file__).parent
HOOKS = {'runtime.lua': 'editor_debug.lua', 'input.lua': 'editor_input.lua',
         'restart.lua': 'editor_restart.lua', 'timeline.lua': 'editor_timeline.lua',
         'parameters.lua': 'editor_parameters.lua'}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build(source, destination, support, classic, lite):
    if lite:
        build_lite(source, destination, classic)
    else:
        clone(source, destination)
    game = destination / 'Contents/Resources/game'
    shutil.copy2(support, game / 'macos/editor_support.lua')
    for name, target in HOOKS.items():
        shutil.copy2(HERE / name, game / 'macos' / target)
    boot = game / 'android/main.lua'
    content = boot.read_text()
    anchor = '    GameInit()\n'
    if content.count(anchor) != 1:
        raise RuntimeError('Boss Rush HD 的启动入口已变更，无法安装调试接口。')
    boot.write_text(content.replace(anchor, anchor + "    load('game/macos/editor_debug.lua').install()\n"))
    binary = destination / 'Contents/MacOS/BossRushHD'
    binary.rename(binary.with_name('LuaSTGNativeDebug'))
    data = plistlib.loads((source / 'Contents/Info.plist').read_bytes())
    data.update(CFBundleExecutable='LuaSTGNativeDebug', CFBundleName='LuaSTG Native Debug',
                CFBundleDisplayName='LuaSTG Native Debug', CFBundleIdentifier='org.luastg.editor.ava.preview')
    (destination / 'Contents/Info.plist').write_bytes(plistlib.dumps(data))
    subprocess.run(['codesign', '--force', '--deep', '--sign', '-', str(destination)], check=True)
    subprocess.run(['codesign', '--verify', '--deep', '--strict', str(destination)], check=True)


def prepare(macos, destination, lite):
    source = macos / 'dist/Boss Rush HD.app'
    stamp = destination.parent / 'engine-cache.json'
    try:
        cached = json.loads(stamp.read_text())
    except (OSError, ValueError):
        cached = None
    scripts = ['prepare.py', *HOOKS]
    if lite:
        scripts.extend(['lite.py', 'lite_root.lua'])
    recipe = {name: digest(HERE / name) for name in scripts}
    reusable = (isinstance(cached, dict) and cached.get('source') == str(source)
                and cached.get('lite') == lite and cached.get('recipe') == recipe
                and (destination / 'Contents/MacOS/LuaSTGNativeDebug').is_file()
                and (destination / 'Contents/Resources/game/macos/editor_debug.lua').is_file()
                and (destination / 'Contents/_CodeSignature/CodeResources').is_file())
    support = sorted(macos.parent.parent.glob('LuaSTG_aex*/game/packages/thlib-scripts/THlib/editor.lua'))
    binary = source / 'Contents/MacOS/BossRushHD'
    classic = support[0].parents[2] / 'thlib-resources' if support else None
    if lite and reusable and (not binary.is_file() or not classic or
                              not all((classic / path).is_file() for path in CLASSIC_FILES)):
        subprocess.run(['codesign', '--verify', '--deep', '--strict', str(destination)], check=True)
        print('使用独立精简库，未检查到原始构建或 AEX 目录。', flush=True)
        return cached['classic']
    if not binary.is_file():
        raise RuntimeError('请先执行 Boss Rush HD/macos/build.py，生成原生应用。')
    if not support:
        raise RuntimeError('未找到编辑器 THlib 接口：需要同目录的 LuaSTG_aex*/game/packages/thlib-scripts/THlib/editor.lua。')
    signature = source / 'Contents/_CodeSignature/CodeResources'
    files = [source / 'Contents/Info.plist', binary, source / 'Contents/Resources/game/android/main.lua', support[0]]
    if lite:
        files.extend(classic / path for path in CLASSIC_FILES)
    identity = {'source': str(source), 'lite': lite, 'recipe': recipe, 'classic': str(classic),
                'signature': digest(signature) if signature.is_file() else None,
                'files': [[str(p), p.stat().st_size, p.stat().st_mtime_ns] for p in files]}
    if reusable and cached == identity:
        print('复用已缓存的原生引擎：' + str(destination), flush=True)
        return str(classic)

    # 同一固定目录只保留一套运行库。新包签名验证通过后才替换旧包。
    print('更新原生引擎缓存：' + str(source), flush=True)
    with tempfile.TemporaryDirectory(dir=destination.parent) as temp:
        app = Path(temp) / destination.name
        build(source, app, support[0], classic, lite)
        previous = Path(temp) / 'previous.app'
        if destination.exists():
            destination.rename(previous)
        try:
            app.rename(destination)
        except OSError:
            if previous.exists():
                previous.rename(destination)
            raise
        stamp.write_text(json.dumps(identity, ensure_ascii=False), encoding='utf-8')
    return str(classic)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--macos', type=Path, required=True)
    parser.add_argument('--manifest', type=Path, required=True)
    args = parser.parse_args()
    manifest = json.loads(args.manifest.read_text())
    lite = manifest.get('LiteRuntime', True)
    destination = Path(manifest['ApplicationPath'])
    print('调试运行库：' + ('精简版' if lite else '完整版'), flush=True)
    classic = prepare(args.macos.resolve(), destination, lite)
    # 运行参数不属于引擎。切换工程、符卡、种子或初始位置时无需改动签名包。
    fields = {'output': manifest['OutputDirectory'], 'mode': manifest['Mode'], 'lite': lite,
              'stage': manifest.get('Stage') or '', 'cheat': manifest['Cheat'], 'smoke': manifest['SmokeFrames'],
              'trace': manifest.get('TraceInput', False), 'resources': classic}
    timeline = manifest.get('Timeline')
    if timeline:
        fields.update(frames=timeline['Frames'], seed=timeline['Seed'],
                      x=timeline['X'], y=timeline['Y'],
                      parameters=timeline.get('SampleParameters', True),
                      loops=timeline.get('SampleLoopVariables', True))
    data = Path(manifest['DataDirectory'])
    data.mkdir(parents=True, exist_ok=True)
    (data / 'editor_config.json').write_text(json.dumps(fields, ensure_ascii=False), encoding='utf-8')
    print('预览应用：' + str(destination), flush=True)
    print('调试数据：' + str(data), flush=True)


if __name__ == '__main__':
    main()
