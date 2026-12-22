-- 编辑器专用入口。保留原生帧循环和 THlib 战斗模块，工程由 editor_debug 加载。
function IncludeLuaFile(path)
    DoFile(path)
end

-- se.lua 枚举整套音色。这里只登记路径，首次播放或查询状态时才解码。
-- 通过 FindResSound 覆盖播放、停止和变速等入口，工程自带音效仍由项目加载。
local pending = {}
local loadSound, findSound = LoadSound, FindResSound
local check, enum, remove = lstg.CheckRes, lstg.EnumRes, lstg.RemoveResource
function LoadSound(name, path, ...)
    if AndroidPlatform.normalize(path):match('^THlib/se/') then
        pending[name] = path
        return
    end
    return loadSound(name, path, ...)
end
Include('THlib/THlib.lua')
LoadSound = loadSound
function FindResSound(name)
    local path = pending[name]
    if path then
        local pool = GetResourceStatus()
        SetResourceStatus('global')
        local ok, err = pcall(loadSound, name, path)
        SetResourceStatus(pool)
        if not ok then error(err) end
        pending[name] = nil
    end
    return findSound(name)
end
function lstg.CheckRes(kind, name)
    if kind == 5 and pending[name] then return 'global' end
    return check(kind, name)
end
function lstg.EnumRes(kind)
    local global, scene = enum(kind)
    if kind == 5 then
        for name in pairs(pending) do global[#global + 1] = name end
    end
    return global, scene
end
function lstg.RemoveResource(pool, kind, name)
    if pool == 'global' and kind == 5 and pending[name] then
        pending[name] = nil
        return
    end
    return remove(pool, kind, name)
end
_editor_class, _editor_boss, _sc_table, _sc_pr_table = {}, {}, {}, {}
_infinite = 4294967296
GlobalAddAchievement = true

-- 使用兼容层约定的默认 Boss 外观和练习背景。
LoadTexture('Rumia', 'Resources/BossImage/Rumia.png')
LoadImageFromFile('bright', 'Resources/Special/bright.png')
Include('mod/BG/TH06/TH06_bg.lua')

-- 入口仍名为 menu，以兼容 stage.group。调试结束返回标题时直接退出预览。
stage_menu = stage.New('menu', true, true)
local entered = false
function stage_menu:init()
    if entered then return stage.QuitGame() end
    entered = true
    -- System 初始化读取 scoredata，须等 GameInit 完成存档初始化。
    SetResourceStatus('global')
    Include('Resources/System/system.lua')
    InitAllClass()
    SetResourceStatus('stage')
end
