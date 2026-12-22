-- Wine 上的 Sub 在初始化 Direct2D 前就可以运行对象池与帧逻辑。
-- 仅用于独立采样进程和命令行自检。正常 Windows 渲染、游戏调试走原发行版入口。
local ffi=require('ffi')
ffi.cdef[[const char *wine_get_version(void); void __stdcall ExitProcess(unsigned int);]]
if not pcall(function() return ffi.load('ntdll').wine_get_version() end) then return end
local f=assert(io.open('NativeDebug/current/config.json','rb'))
local config=cjson.decode(f:read('*a')); f:close()
if config.frames<=0 and config.smoke<=0 then return end

local function run()
    local function replace(name,fn)
        lstg[name],_G[name]=fn,fn
    end
    local function noop() end
    for name in ([[
        SetImageCenter SetImageState SetAnimationCenter SetAnimationState SetFontState
        SetAnimationScale SetTextureSamplerState SetTexturePreMulAlphaState SetImgState SetParState
        PushRenderTarget PopRenderTarget RenderClear SetViewport SetScissorRect SetOrtho
        SetPerspective SetFog SetZBufferEnable ClearZBuffer CacheTTFString
        PlaySound StopSound PauseSound ResumeSound PauseMusic PlayMusic StopMusic ResumeMusic
        SetBGMLoop SetBGMVolume SetSEVolume SetSESpeed SetBGMSpeed UpdateSound
        ParticleStop ParticleFire ParticleSetEmission
    ]]):gmatch('%S+') do replace(name,noop) end
    for _,key in ipairs({'GetSoundState','GetMusicState'}) do replace(key,function() return 'stopped' end) end
    for _,key in ipairs({'ParticleGetn','ParticleGetEmission'}) do replace(key,function() return 0 end) end

    -- 记录图片声明中的碰撞盒，赋值 img 时交给 Sub 的原生碰撞系统。
    local pools={global={},stage={}}
    local function lookup(kind,name)
        local key=kind..':'..name
        return pools.stage[key] or pools.global[key]
    end
    local function add(kind,name,record)
        record.pool=GetResourceStatus()
        pools[record.pool][kind..':'..name]=record
    end
    local function shape(a,b,rect) return {a=a or 0,b=b or 0,rect=not not rect} end
    replace('LoadImage',function(name,tex,x,y,w,h,a,b,rect) add(2,name,shape(a,b,rect)) end)
    replace('LoadAnimation',function(name,tex,x,y,w,h,n,m,t,a,b,rect) add(3,name,shape(a,b,rect)) end)
    replace('LoadPS',function(name,path,img,a,b,rect) add(6,name,shape(a,b,rect)) end)
    for key,kind in pairs({LoadTexture=1,LoadMusic=4,LoadSound=5,LoadFont=7,LoadTTF=8,LoadFX=9,LoadModel=10}) do
        replace(key,function(name,path) add(kind,name,{path=path}) end)
    end
    replace('CreateRenderTarget',function(name,w,h) add(1,name,{w=w or setting.resx,h=h or setting.resy}) end)
    replace('GetTextureSize',function(name)
        local tex=assert(lookup(1,name),'未加载纹理 '..name)
        if not tex.w then
            local bytes=assert(lstg.LoadTextFile(tex.path))
            local function int(i)
                local a,b,c,d=bytes:byte(i,i+3)
                return ((a*256+b)*256+c)*256+d
            end
            assert(bytes:sub(2,4)=='PNG','无窗口模式无法读取纹理尺寸 '..tex.path)
            tex.w,tex.h=int(17),int(21)
        end
        return tex.w,tex.h
    end)
    replace('CheckRes',function(kind,name)
        local r=lookup(kind,name)
        return r and r.pool
    end)
    replace('EnumRes',function(kind)
        local function names(pool)
            local list={}
            for key in pairs(pool) do
                local name=key:match('^'..kind..':(.*)')
                if name then list[#list+1]=name end
            end
            return list
        end
        return names(pools.global),names(pools.stage)
    end)
    replace('RemoveResource',function(pool,kind,name)
        if not kind then pools[pool]={} else pools[pool][kind..':'..name]=nil end
    end)
    local images=setmetatable({},{__mode='k'})
    local get,set=lstg.GetAttr,lstg.SetAttr
    replace('GetAttr',function(o,k)
        if k=='img' then return images[o] end
        return get(o,k)
    end)
    replace('SetAttr',function(o,k,v)
        if k~='img' then return set(o,k,v) end
        if images[o]==v then return end
        images[o]=v
        if type(v)~='string' then return end
        local r=lookup(2,v) or lookup(3,v) or lookup(6,v)
        assert(r,'找不到图像、动画或粒子 '..v)
        set(o,'a',r.a); set(o,'b',r.b); set(o,'rect',r.rect)
    end)
    local meta={__index=GetAttr,__newindex=SetAttr}
    replace('New',function(class,...)
        local o,init=lstg._New(class)
        setmetatable(o,meta)
        if init then o[1][1](o,...) end
        return o
    end)
    package.loaded['lib.debug.AllView']=true
    lstg.DoFile('core.lua')
    local original=FrameFunc
    require('foundation.SceneManager').update()
    assert(FrameFunc~=original,'控制器入口没有加载')
    while not FrameFunc() do end
end
local ok,message=xpcall(run,debug.traceback)
if not ok then
    local status=assert(io.open('User/ava-status.txt','wb'))
    status:write('ERROR ',message); status:close()
end
-- 数据和状态已写完，不能返回到尚未建立图形设备的主循环。
ffi.C.ExitProcess(ok and 0 or 1)
