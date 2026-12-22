-- 编辑器场景独立于宿主的录像/练习关卡注册表，重开必须恢复自己的初态。
local T={}
local function copy(value,seen)
    if type(value)~='table' then return value end
    seen=seen or {}
    if seen[value] then return seen[value] end
    local result={};seen[value]=result
    for k,v in pairs(value) do result[copy(k,seen)]=copy(v,seen) end
    return setmetatable(result,getmetatable(value))
end

function T.install(target,onRestart)
    local definition=assert(stage.stages[target],'未找到编辑器调试场景')
    local group=definition.group
    local blueprint={}
    for k,v in pairs(definition) do if k~='group' then blueprint[k]=copy(v) end end
    local initial=copy(lstg.var)
    initial.stage_name=target
    initial.ran_seed=initial.ran_seed or ((os.time()%65536)*877)%65536
    lstg.var.ran_seed=initial.ran_seed
    local rawRestart,rawPractice=stage.Restart,stage.group.PracticeStart
    local restart
    local function active()
        return stage.current_stage and stage.current_stage.stage_name==target
            and not ext.replay.IsReplay() and not (GameNet and GameNet.active())
    end
    local function handleOrder()
        local order=ext.GetPauseMenuOrder()
        if active() and (order=='推把' or order=='重新开始' or order=='再放送') then
            restart();return true
        end
        return false
    end
    local function freshScene()
        local scene={}
        for k,v in pairs(blueprint) do scene[k]=copy(v) end
        setmetatable(scene,getmetatable(definition))
        scene.group=group;scene.name=scene.name or target
        local initialize,frame=scene.init,scene.frame
        function scene:init()
            last=nil
            initialize(self)
        end
        function scene:frame()
            if handleOrder() then return end
            return frame(self)
        end
        stage.stages[target]=scene
        if group then group[target]=scene end
        return scene
    end
    function restart()
        -- 下帧通过正常切关流程销毁旧弹幕/自机和协程，重新执行 init；不复用战斗中的场景对象。
        freshScene()
        task.Clear(ext.pause_menu);ext.pause_menu:init()
        ext.pop_pause_menu=nil;ext.rep_over=nil
        ContinueGame=false
        KeyState={};KeyStatePre={}
        SetSuperPause(0)
        if AndroidPauseCache then AndroidPauseCache.invalidate() end
        stage.preserve_res=true
        stage.Set('none',target)
        lstg.nextvar=copy(initial);lstg.nexttmpvar=nil
        if onRestart then onRestart() end
        lstg.SystemLog('AVA_DEBUG_RESTART: stage='..target)
    end
    stage.Restart=function(...)
        if active() then return restart() end
        return rawRestart(...)
    end
    stage.group.PracticeStart=function(name,...)
        if active() and name==target then return restart() end
        return rawPractice(name,...)
    end
    local frame=FrameFunc
    function FrameFunc()
        handleOrder()
        return frame()
    end
    freshScene()
end
return T
