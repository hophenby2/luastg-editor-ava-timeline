-- Sub 的 DefaultScene 在第一帧装载本文件，返回后会注册类、初始化存档。
local function status(text)
    local f=assert(io.open('User/ava-status.txt','wb'))
    f:write(text);f:close()
end
local function fail(message)
    status('ERROR '..tostring(message))
    lstg.Log(4,tostring(message))
    return true
end
-- 仅供 --native-debug-smoke 验证实际的 AEX 调试关卡，不改动手动调试入口。
local function smoke(config)
    local target=config.mode=='spell' and 'SC Debugger@SC Debugger' or config.stage
    GetInput=function()
        for k in pairs(setting.keys) do KeyState[k]=false;KeyStatePre[k]=false end
    end
    ChangeGameTitle=function() end
    RenderFunc=function() end
    local frames,peak=0,0
    FrameFunc=function()
        local ok,result=xpcall(function()
            if frames==0 and target~='' then
                lstg.var.player_name='reimu_player'
                lstg.var.rep_player='Reimu'
                stage.group.PracticeStart(target)
            end
            for _=1,12 do
                boss_ui.active_count=0
                DoFrame()
                frames=frames+1
                local n=0
                for _,o in ObjList(GROUP_ENEMY_BULLET) do n=n+1 end
                peak=math.max(peak,n)
                if frames>=config.smoke then
                    local report={version=GetVersionName(),frames=frames,stage=stage.current_stage.stage_name,
                        player=not not (player and IsValid(player)),peak=peak}
                    local out=assert(io.open('User/editor-test.json','wb'))
                    out:write(cjson.encode(report));out:close()
                    return true
                end
            end
            return false
        end,debug.traceback)
        if not ok then return fail(result) end
        return result
    end
end
local function start()
    local file=assert(io.open('NativeDebug/current/config.json','rb'))
    local config=cjson.decode(file:read('*a'));file:close()
    config.status=status
    lstg.SystemLog=function(text) lstg.Log(2,text) end
    Include 'THlib.lua'
    spellcard_background=spellcard_background or default_spellcard_background
    temple_background=temple_background or default_stage_background
    local capture=config.frames>0
    if not capture then
        Include '_editor_output.lua'
        if config.mode=='spell' then Include 'THlib/UI/scdebugger.lua'
        elseif config.mode=='stage' then
            _debug_stage_name=config.stage
            Include 'THlib/UI/debugger.lua'
        end
        if config.smoke>0 then smoke(config) end
        return
    end

    local timeline=dofile('ava/timeline.lua').new(config)
    if timeline.installParameters then timeline.installParameters() end
    timeline.seed()
    Include '_editor_output.lua'
    local selected=assert(_editor_class[_boss_class_name],'找不到选择的 Boss')
    -- 单卡导出只保留选中卡，编译器在前面加的入场移动不参与采样。
    local card=assert(selected.cards[2],'未生成选中的符卡')
    selected.cards={card}
    timeline.watch(card)
    local target='Ava@Ava'
    lstg.var.player_name='reimu_player'
    lstg.var.rep_player='Reimu'
    lstg.var.is_practice=true
    lstg.var.stage_name=target
    stage.group.New('Ava','menu',{lifeleft=7,power=400,faith=50000,bomb=2},false)
    local scene=stage.group.AddStage('Ava',target,{lifeleft=7,power=400,faith=50000,bomb=2},false)
    scene.init=function(self)
        _init_item(self)
        New(assert(reimu_player,'缺少内置自机插件'))
        timeline.placePlayer()
        New(temple_background)
        task.New(self,function()
            task.Wait(30)
            last=New(selected,selected.cards)
        end)
    end
    scene.frame=function() end
    stage.next_stage=scene
    ChangeGameTitle=function() end
    FrameFunc=function()
        local ok,quit=xpcall(function() return timeline.step(target) end,debug.traceback)
        if not ok then return fail(quit) end
        return quit
    end
end
local ok,err=xpcall(start,debug.traceback)
if not ok then
    fail(err)
    FrameFunc=function() return true end
    RenderFunc=function() end
end
