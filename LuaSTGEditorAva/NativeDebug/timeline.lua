-- 只在符卡控制器的采样进程使用。每次 DoFrame 之后写一帧，不按渲染帧插值。
local T={}
-- Sub 的 io.open 不允许 Windows 编辑器同时读帧。只共享读权限，
-- 每个数据块写完即可见，读端会等完整帧到齐才更新索引。
local function frameFile(ffi)
    local path='User/ava-frames.bin'
    if ffi.os~='Windows' then return assert(io.open(path,'wb')) end
    ffi.cdef[[
        void * __stdcall CreateFileA(const char*,uint32_t,uint32_t,void*,uint32_t,uint32_t,void*);
        int __stdcall WriteFile(void*,const void*,uint32_t,uint32_t*,void*);
        int __stdcall CloseHandle(void*);
    ]]
    local api=ffi.C
    local h=api.CreateFileA(path,0x40000000,1,nil,2,0x80,nil)
    assert(h~=ffi.cast('void*',-1),'无法创建采样文件')
    local size=ffi.new('uint32_t[1]')
    return {
        write=function(_,s)
            return api.WriteFile(h,s,#s,size,nil)~=0 and size[0]==#s
        end,
        flush=function() end,
        close=function() return api.CloseHandle(h)~=0 end
    }
end
function T.new(config)
    local ffi=require('ffi')
    -- 与 SpellTimeline.Sample 一致。每帧先写编号、对象数、弹数，再写对象数组。
    local row=ffi.typeof([[
        struct { uint32_t id; float x,y,vx,vy,a,b,rot; int32_t timer;
                 uint16_t name; uint8_t group,kind,color,flags; uint16_t reserved; }
    ]])
    assert(ffi.sizeof(row)==44)
    local rows,capacity=nil,0
    local header=ffi.new('uint32_t[6]')
    local nodes,nodeCapacity=nil,0
    local data=frameFile(ffi)
    local names=assert(io.open('User/ava-classes.tsv','wb'))
    local ids=setmetatable({},{__mode='k'})
    local classes={}
    local serial,count,age,bytes=0,0,0,0
    local started,ended=false,false
    local controller={}
    local params,objects
    if config.parameters or config.loops then
        local module
        if config.sub then module=dofile('ava/parameters.lua')
        else
            local file=cc.FileUtils:getInstance():getStringFromFile('game/macos/editor_parameters.lua')
            module=assert(loadstring(file,'@macos/editor_parameters.lua'))()
        end
        params=module.new(config,ids)
        controller.installParameters=params.install
    end
    local win=lstg.WindowHelper and lstg.WindowHelper:getInstance()
    if win and win.setVisible then win:setVisible(false) end
    SetSEVolume(0);SetBGMVolume(0)
    local function neutral() return false end
    GetKeyState=neutral;lstg.GetKeyState=neutral
    GetLastKey=function() return 0 end;lstg.GetLastKey=GetLastKey
    GetInput=function()
        if config.sub then
            for k in pairs(setting.keys) do KeyState[k]=false;KeyStatePre[k]=false end
        else LoadSaveInputState({}) end
    end
    function controller.seed()
        lstg.var.ran_seed=config.seed
        ran:Seed(config.seed)
        math.randomseed(config.seed)
    end
    function controller.placePlayer()
        assert(player and IsValid(player),'符卡采样未创建自机')
        player.x,player.y=config.x,config.y
        player.protect=120
        cheat=true
    end
    function controller.watch(card)
        local keys={}
        for name,class in pairs(_editor_class) do
            if type(name)=='string' and type(class)=='table' then keys[#keys+1]=name end
        end
        table.sort(keys)
        for i,name in ipairs(keys) do
            assert(i<=65535,'工程中定义的类型过多')
            classes[_editor_class[name]]=i
            names:write(i,'\t',name:gsub('[\t\r\n]',' '),'\n')
        end
        names:close()
        local init,del=card.init,card.del
        card.init=function(b,...)
            controller.seed()
            started=true
            lstg.SystemLog('AVA_TIMELINE_START: '..tostring(card.name)..' seed='..config.seed)
            return init(b,...)
        end
        card.del=function(b,...)
            ended=true
            return del(b,...)
        end
        -- 自机、操作和菜单不受编辑器窗口焦点影响，采样期间仅执行游戏逻辑。
        RenderFunc=function() end
    end
    local function category(o,g)
        if o==player then return 1 end
        if o.IsBoss or (config.sub and o._bosssys) then return 2 end
        if (GROUP and g==GROUP.LASER) or o.IsLaser or o.IsBentLaser then return 4 end
        local class=o.logclass or o.class
        if config.sub and class and (class==laser or class.base==laser or class==laser_bent or class.base==laser_bent) then return 4 end
        if class and (class==_object or class.base==_object) then return 5 end
        if g==1 or g==5 or g==12 then return 3 end
        if g==2 or g==7 then return 6 end
        if g==6 or g==11 then return 7 end
        if g==3 then return 8 end
        if classes[class] then return 5 end
        return 0
    end
    local function sample()
        local n,bullets,points=0,0,0
        if params then objects={} end
        for g=0,15 do
            for _,o in ObjList(g) do
                if n==capacity then
                    capacity=math.max(1024,capacity*2)
                    local nextRows=ffi.new(ffi.typeof('$[?]',row),capacity)
                    if rows then ffi.copy(nextRows,rows,n*44) end
                    rows=nextRows
                end
                local id=ids[o]
                if not id then serial=serial+1;id=serial;ids[o]=id end
                local r=rows[n];n=n+1
                if params then objects[n]=o end
                local kind=category(o,g)
                if kind==3 or kind==4 then bullets=bullets+1 end
                r.id,r.group,r.kind=id,g,kind
                r.name=classes[o.logclass] or classes[o.class] or 0
                r.x,r.y,r.vx,r.vy=o.x,o.y,o.vx,o.vy
                r.a,r.b,r.rot,r.timer=o.a,o.b,o.rot,o.timer
                r.flags=(o.colli and 1 or 0)+(o.rect and 2 or 0)+(o.hide and 4 or 0)
                r.color=tonumber(o._index or o.index) or 0
                if kind==4 and o.data and (config.sub or (o.IsBentLaser and o.data.raw)) then
                    -- Sub 的时间采样间隔以 1/60 为单位，60 对应逐节点取样。
                    local curve=config.sub and o.data or o.data.raw
                    local samples=config.sub and curve:SampleByTime(60)
                    local size=samples and #samples or curve:getNodeCount()
                    if points+size>nodeCapacity then
                        nodeCapacity=math.max(1024,nodeCapacity*2,points+size)
                        local nextNodes=ffi.new('float[?]',nodeCapacity*4)
                        if nodes then ffi.copy(nextNodes,nodes,points*16) end
                        nodes=nextNodes
                    end
                    for i=1,size do
                        local point=samples and samples[i] or curve:getNodePosition(i)
                        local j=points*4
                        nodes[j],nodes[j+1],nodes[j+2],nodes[j+3]=id,point.x,point.y,samples and o.w or curve:getNodeWidth(i)
                        points=points+1
                    end
                    r.flags=r.flags+16
                    r.a,r.b=size,o.w or 0
                elseif kind==4 and o.l1 and o.l2 and o.l3 then
                    r.a,r.b=o.l1+o.l2+o.l3,o.w or 0
                    r.flags=r.flags+8
                end
            end
        end
        local packed,rawSize='',0
        if params then
            packed,rawSize=params.encode(objects)
            if not packed then return false,'parameters' end
        end
        local frameBytes=24+n*44+points*16+#packed
        if bytes+frameBytes>384*1024*1024 then return false end
        count=count+1
        header[0],header[1],header[2],header[3]=count,n,bullets,points
        header[4],header[5]=#packed,rawSize
        assert(data:write(ffi.string(header,24)))
        if n>0 then assert(data:write(ffi.string(rows,n*44))) end
        if points>0 then assert(data:write(ffi.string(nodes,points*16))) end
        if #packed>0 then assert(data:write(packed)) end
        bytes=bytes+frameBytes
        if count%30==0 then data:flush() end
        return true
    end
    local function finish(reason)
        assert(data:close())
        if config.sub then config.status('DONE '..reason) end
        lstg.SystemLog('AVA_TIMELINE_DONE: '..count..' '..reason)
        return true
    end
    function controller.step(target)
        -- 使用固定的逻辑步长，批量推进，避免显示刷新率或拖动时间轴影响弹道。
        for _=1,24 do
            age=age+1
            if player and IsValid(player) then player.protect=120 end
            if params then params.beginFrame() end
            if config.sub then boss_ui.active_count=0 end
            DoFrame()
            assert(stage.current_stage and stage.current_stage.stage_name==target,'符卡提前跳转到了其他场景')
            if started then
                local ok,reason=sample()
                if not ok then return finish(reason or 'limit') end
                if ended or count>=config.frames then return finish(ended and 'end' or 'frames') end
            elseif age>3600 then error('等待符卡开始超时，请检查符卡的 before 逻辑。') end
        end
        return false
    end
    return controller
end
return T
