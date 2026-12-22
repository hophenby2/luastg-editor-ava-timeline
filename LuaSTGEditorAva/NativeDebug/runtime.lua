-- 在 Boss Rush HD 已验证的 Mac 游戏循环内安装编辑器调试入口。
local T={}
function T.install()
    local fu=cc.FileUtils:getInstance()
    local config=DeSerialize(fu:getStringFromFile(fu:getWritablePath()..'editor_config.json'))
    scoredata.PlayerBrand=scoredata.PlayerBrand or '编辑器调试'
    scoredata.version=ui.version
    local frame=FrameFunc
    local started,frames,peak,captured=false,0,0,false
    local target,inputMask
    local timeline
    if config.frames then
        timeline=assert(loadstring(fu:getStringFromFile('game/macos/editor_timeline.lua')))().new(config)
    end
    local function setup()
        -- 资源优先取当前编译工程，其余继续使用原生游戏兼容层。
        local resolve=AndroidPlatform.resolve
        AndroidPlatform.resolve=function(path)
            local normalized=AndroidPlatform.normalize(path)
            local compiled=config.output..'/'..normalized
            if fu:isFileExist(compiled) then return compiled end
            local original=resolve(path)
            if fu:isFileExist(original) then return original end
            local classic=config.resources..'/'..normalized
            if fu:isFileExist(classic) then return classic end
            return original
        end
        local classes,cards=_editor_class,_sc_table
        lstg.DoFile('macos/editor_support.lua')
        -- 经典编辑器的换图节点使用全局入口，宿主把同一接口放在 bullet 类表上。
        ChangeBulletImage=ChangeBulletImage or bullet.ChangeImage
        for name,value in pairs(classes) do _editor_class[name]=value end
        _sc_table=cards
        spellcard_background=spellcard_background or _SC_BG
        temple_background=temple_background or TH06_bg
        for name,value in pairs(VALUE_SET) do _G['MOVE_'..name]=value end
        for name,value in pairs(GROUP) do _G['GROUP_'..name]=value end
        for name,value in pairs(LAYER) do _G['LAYER_'..name]=value end
        for name,value in pairs(COLOR) do _G['COLOR_'..name]=value end
        local newObject=New
        New=function(class,...)
            if class==mask_fader then mask_fader:Do(...);return end
            return newObject(class,...)
        end
        lstg.New=New
        local init=boss.init
        boss.init=function(self,x,y,name,cardList,bg,diff,...)
            if type(name)=='string' then
                -- 编辑器传入背景对象，Boss Rush 框架需要背景类并由其统一创建。
                if bg and IsValid(bg) then local bgClass=bg.class;Del(bg);bg=bgClass end
                return init(self,x,y,cardList,bg,diff,name,'Rumia')
            end
            return init(self,x,y,name,cardList,bg,diff,...)
        end
        local new,add=stage.group.New,stage.group.AddStage
        stage.group.New=function(title,stages,name,items,practice,difficulty)
            if type(items)~='table' then return new(title,stages,name,items,practice) end
            local group=new(title,stages,name,practice,difficulty);group.item_init=items;return group
        end
        stage.group.AddStage=function(group,name,items,practice)
            if type(items)~='table' then return add(group,name,items,practice) end
            local result=add(group,name,practice);result.item_init=items;return result
        end
        stage.group.DefStageFunc=function(name,key,value) stage.stages[name][key]=value end
        stage.group.FinishReplay=stage.group.FinishReplay or function() end
        local loadMusic=LoadMusic
        LoadMusic=function(name,path,loopEnd,loopLength,...)
            musicList[name]=musicList[name] or {loopEnd or 1,loopLength or 0}
            return loadMusic(name,path,loopEnd,loopLength,...)
        end
        local prior={};for name in pairs(stage.stages) do prior[name]=true end
        -- Boss Rush 用数值编号记录符卡历史；调试记录只写入本次隔离数据目录。
        local cardNew=boss.card.New
        local cardId=0
        for id in pairs(spell_card_data) do if type(id)=='number' then cardId=math.max(cardId,id) end end
        boss.card.New=function(...)
            local card=cardNew(...);cardId=cardId+1;card.card_id=cardId
            spell_card_data[cardId]={}
            for _,entry in ipairs(player_list) do spell_card_data[cardId][entry[2]]={0,0} end
            spell_card_data[cardId].reimu_player=spell_card_data[cardId].reimu_player or {0,0}
            return card
        end
        -- 原编辑器用移动卡标记选中符卡；在当前框架中直接取该卡进行独立调试。
        local selectedCard
        boss.move=boss.move or {}
        boss.move.New=function() selectedCard=_tmp_sc;return {is_move=true} end
        SetResourceStatus('global')
        if timeline then
            timeline.seed()
            if timeline.installParameters then timeline.installParameters() end
        end
        lstg.DoFile(config.output..'/_editor_output.lua')
        if not timeline then assert(loadstring(fu:getStringFromFile('game/macos/editor_input.lua')))().install() end
        local added={}
        for name,s in pairs(stage.stages) do
            if not prior[name] then
                added[#added+1]=name
                local initialize=s.init
                s.init=function(self)
                    self.init_death=lstg.var.dead or 0;self.stop_watch=lstg.StopWatch()
                    initialize(self)
                end
            end
        end
        table.sort(added)
        if config.mode=='spell' or (#added==0 and _boss_class_name) then
            local selected=assert(_editor_class[_boss_class_name], '未找到选中的符卡所属 Boss')
            selected.cards={assert(selectedCard, '选中符卡未生成')}
            if timeline then timeline.watch(selectedCard) end
            target='Ava 符卡调试'
            local scene=stage.New(target,false,false)
            scene.group={title='menu',difficulty=1,number=1};scene.number=1
            function scene:init()
                self:Option()
                if timeline then timeline.placePlayer() end
                New(temple_background)
                task.New(self,function() task.Wait(30);last=New(selected,selected.cards) end)
            end
            function scene:frame() task.Do(self) end
            scene.render=stage.group.render
            if timeline then scene.frame=function() end end -- DoFrame 已在场景帧之前执行 task.Do。
        else
            target=config.stage~='' and config.stage or added[1]
            if not target then
                -- 只有代码节点的文件仍在独立场景中执行和显示。
                target='Ava 代码调试';local scene=stage.New(target,false,false)
                scene.group={title='menu',difficulty=1,number=1};scene.number=1
                function scene:init() self:Option() end
                scene.render=stage.group.render
            end
        end
        InitAllClass()
        lstg.var.player_name='reimu_player';lstg.var.rep_player='Reimu'
        lstg.var.is_practice=true;lstg.var.cheat=config.cheat;lstg.var.__input_version=2
        lstg.var.__drops_version=2;lstg.var.__rank_version=1;lstg.var.__revive_version=2
        if timeline then
            timeline.seed()
        else
            assert(loadstring(fu:getStringFromFile('game/macos/editor_restart.lua')))().install(target,function()
                frames=0;peak=0;captured=false;inputMask=nil
            end)
        end
        lstg.WindowHelper:getInstance():setTitle('LuaSTG 编辑器 · Mac 原生调试')
        stage.Set('none',target)
        lstg.SystemLog('AVA_DEBUG_START: mode='..config.mode..' stage='..target..' project='..config.output)
    end
    local ignoreFocus=function() end
    function FrameFunc()
        -- 无人值守的采样和构建自检不应把后台暂停时间算作战斗帧。
        if timeline or config.smoke>0 then AndroidFocus=ignoreFocus end
        if timeline and started then return timeline.step(target) end
        if started and (config.cheat or config.smoke>0) and player and IsValid(player) then player.protect=120 end
        local quit=frame()
        if not started and stage.current_stage and stage.current_stage.stage_name=='menu'
                and (config.lite or stage.current_stage.timer>=30) then
            started=true;setup()
        end
        if started and stage.current_stage and stage.current_stage.stage_name==target then
            frames=frames+1;local bullets=0
            if config.trace and player and IsValid(player) then
                local mask=''
                for _,key in ipairs({'left','right','up','down','shoot','slow'}) do
                    if KeyIsDown(key) then mask=mask..key..',' end
                end
                if mask~=inputMask then
                    lstg.SystemLog(string.format('AVA_DEBUG_INPUT: keys=%s x=%.3f y=%.3f',mask,player.x,player.y))
                    inputMask=mask
                end
            end
            for _ in ObjList(GROUP.ENEMY_BULLET) do bullets=bullets+1 end
            peak=math.max(peak,bullets)
            if config.smoke>0 and frames>=config.smoke and not captured then
                captured=frames
                local report={frames=frames,peak=peak,stage=target,mode=config.mode,renderer=lstg.AndroidRendererInfo(),
                    version=GetVersionName(),player=player and IsValid(player),objects=GetnObj()}
                local out=assert(io.open('User/editor-test.json','wb'));out:write(Serialize(report));out:close()
                plus.CreateDirectory('snapshot');Snapshot('snapshot/editor-debug.png')
                lstg.SystemLog('AVA_DEBUG_PASS: '..Serialize(report))
            elseif captured and frames>=captured+30 then return true end
        end
        return quit
    end
end
return T
