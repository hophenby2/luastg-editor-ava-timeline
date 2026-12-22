"""从一次 Boss Rush HD 构建中提取可复用的 Mac 调试运行库。"""
import json
from pathlib import Path
import shutil
import subprocess


def clone(source, destination):
    """APFS 上按目录克隆。其他文件系统保留框架内的相对符号链接。"""
    destination.parent.mkdir(parents=True, exist_ok=True)
    result = subprocess.run(['/bin/cp', '-cR', str(source), str(destination)], capture_output=True)
    if result.returncode:
        if destination.exists():
            shutil.rmtree(destination)
        shutil.copytree(source, destination, symlinks=True)


# 启动入口、引擎适配层、战斗系统和默认场景。绝不遍历原游戏的关卡或素材包。
GAME_PATHS = (
    'core.lua', 'launch.lua', 'android', 'macos', 'shader',
    'Resources/System', 'Resources/BossImage/Rumia.png',
    'Resources/Special/bright.png', 'mod/BG/TH06',
)

CLASSIC_FILES = ('THlib/bullet/smear.psi', 'THlib/music/spellcard.ogg')

UI_FILES = {
    'UI.lua', 'menu.lua', 'font', 'font.lua', 'font_loader.lua', 'debug_mode.lua',
    'run_hud.lua', 'status_row.lua', 'hint.png', 'line.png', 'black.png', 'pause.png',
    'ui_bg.png', 'ui_bg2.png', 'se_notice.wav', 'se_trophy.wav', 'trophy.png',
}


def replace_once(file, start, end, replacement=''):
    """仅改动副本中的指定代码段，检测宿主库接口变化。"""
    code = file.read_text()
    before, found, tail = code.partition(start)
    _, closed, after = tail.partition(end)
    if not found or not closed or start in tail:
        raise RuntimeError(f'{file.name} 结构已变化，请更新精简库适配或切换到完整库。')
    file.write_text(before + replacement + end + after)


def trim_library(lib):
    # 编辑器使用 Card.New 和自己的符卡注册表。Card.add 只服务于原作关卡注册。
    cards = lib / 'enemy/boss_card.lua'
    replace_once(cards, 'local card_ids=', 'local non = {}')
    replace_once(cards, 'function Card.add(', 'function Card:UnlockOD(')
    # 原作的 ANM、碰撞和音效映射只作用于移植关卡。保留标准 THlib 消弹回调。
    (lib / 'bullet/visual_match.lua').write_text("""
OriginalBulletVisual = {}
function OriginalBulletVisual.cancel_bullet(o, into, force)
    o._original_global_cancel = force
    object[into](o)
end
function OriginalBulletVisual.render_laser_anm() return false end
""")
    ui = lib / 'UI'
    # 沿用 THlib 的暂停、HUD 和输入。移除标题注册以及菜单背景的主动加载。
    menu, separator, _ = (ui / 'menu.lua').read_text().partition('function menu:ControlExit(')
    if not separator:
        raise RuntimeError('THlib 菜单结构已变化，请更新精简库适配或切换到完整库。')
    (ui / 'menu.lua').write_text(menu)
    hud = ui / 'UI.lua'
    lines = hud.read_text().splitlines(keepends=True)
    skip = ('title.lua', 'sc_pr.lua', 'menu_bg.png', 'menu_bg_sub.png', 'menu_bg2.png', 'title.png')
    hud.write_text(''.join(line for line in lines if not any(name in line for name in skip)))
    # 使用原生兼容层已经加载的中日文字体。
    font = ui / 'font.lua'
    replace_once(font, 'LoadTTF("pretty", ntext2, 32)', '\n', 'load_text("pretty", 32)')


def build_lite(source, destination, classic):
    src = source / 'Contents'
    dst = destination / 'Contents'
    for path in ('MacOS', 'Frameworks', 'Resources/licenses',
                 'Resources/src/cocos', 'Resources/src/cc', 'Resources/src/core', 'Resources/src/shader'):
        clone(src / path, dst / path)
    for path in ('src/main.lua', 'src/keycode.lua', 'src/LICENSE', 'res/dummy.png', 'res/null.png'):
        dest = dst / 'Resources' / path
        dest.parent.mkdir(exist_ok=True)
        shutil.copy2(src / 'Resources' / path, dest)

    base = src / 'Resources/game'
    game = dst / 'Resources/game'
    for path in GAME_PATHS:
        target = game / path
        if (base / path).is_dir():
            clone(base / path, target)
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(base / path, target)

    def exclude(directory, names):
        rel = Path(directory).relative_to(base).as_posix()
        if rel == 'THlib':
            return {'anm', 'net'}
        if rel == 'THlib/save':
            return {'web', 'transport.lua', 'service.lua'}
        if rel == 'THlib/bullet':
            return {'original_collision.lua', 'original_profiles.lua', 'original_profiles.md', 'visual_match.lua'}
        if rel == 'THlib/misc':
            return {'spell_names.lua'}
        if rel == 'THlib/UI':
            return set(names) - UI_FILES
        if rel == 'THlib/UI/font':
            return {'text.ttf', 'text2.ttf'}
        return set()

    shutil.copytree(base / 'THlib', game / 'THlib', ignore=exclude)
    trim_library(game / 'THlib')
    for path in CLASSIC_FILES:
        (game / path).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(classic / path, game / path)
    shutil.copy2(Path(__file__).with_name('lite_root.lua'), game / 'mod/root.lua')
    # 平台层通过索引枚举资源并匹配路径大小写，必须同步移除未打包的路径。
    files = sorted(p.relative_to(game).as_posix() for p in game.rglob('*') if p.is_file())
    (game / 'asset_index.lua').write_text('return {\n' + ''.join(
        '  ' + json.dumps(path, ensure_ascii=False) + ',\n' for path in files) + '}\n')
    dimensions = (base / 'asset_dimensions.lua').read_text().splitlines(keepends=True)
    (game / 'asset_dimensions.lua').write_text('return {\n' + ''.join(
        line for line in dimensions if '["' in line and (game / line.split('"')[1]).is_file()) + '}\n')
