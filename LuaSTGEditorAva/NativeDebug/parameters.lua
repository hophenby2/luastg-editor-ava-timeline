-- 仅在控制器子进程中安装。帧内探针捕获即将离开作用域的值，帧末再读取挂起的协程。
local M={}
local ffi=require('ffi')
ffi.cdef[[
unsigned long compressBound(unsigned long);
int compress2(unsigned char *, unsigned long *, const unsigned char *, unsigned long, int);
]]
local z=ffi.load(ffi.os=='Windows' and './ava-zlib.dll' or 'z')
local buffer,capacity=nil,0
local size=ffi.new('unsigned long[1]')
local function compress(text)
    local limit=tonumber(z.compressBound(#text))
    if limit>capacity then capacity=limit;buffer=ffi.new('unsigned char[?]',limit) end
    size[0]=capacity
    assert(z.compress2(buffer,size,text,#text,1)==0,'参数帧压缩失败')
    return ffi.string(buffer,tonumber(size[0])),#text
end

local function weak() return setmetatable({},{__mode='k'}) end
local getlocal,getinfo,getupvalue=debug.getlocal,debug.getinfo,debug.getupvalue
local function source(info)
    return (info.source:match('([^/\\]+)$') or '?'):gsub('^@','')..':'..info.currentline
end
local function isObject(t)
    return type(t)=='table' and type(rawget(t,2))=='number' and type(rawget(t,1))=='table'
        and rawget(t[1],'is_class')
end
local function keyName(k)
    local kind=type(k)
    if kind=='string' then return k end
    if kind=='number' or kind=='boolean' then return '['..tostring(k)..']' end
    return '['..kind..']'
end
local function unique(t,k)
    if t[k]==nil then return k end
    local n=2
    while t[k..' ('..n..')']~=nil do n=n+1 end
    return k..' ('..n..')'
end

function M.new(config,ids)
    local api={}
    local parent,created,taskPaths,taskOwners=weak(),weak(),weak(),weak()
    local events,refs,serial={}, {},0
    local eventBytes,overflow=0,false
    local classNames,funcNames=weak(),weak()
    local function className(v)
        if not classNames[v] then
            for k,c in next,_editor_class do if type(k)=='string' then classNames[c]=k end end
        end
        return classNames[v] or 'class '..tostring(rawget(v,7) or '')
    end

    -- 不调用用户表的 __pairs、__index 或 __tostring。对象按本帧 ID 引用，避免复制整张对象图。
    local visited,budget
    local function value(v,path,depth)
        local kind=type(v)
        if kind=='number' then
            if v~=v or math.abs(v)==math.huge then return tostring(v) end
            return v
        end
        if kind=='string' then
            if #v>2048 then return v:sub(1,2048)..'… [字符串过长]' end
            return v
        end
        if kind=='boolean' then return v end
        if kind=='nil' then return 'nil' end
        if kind=='function' then
            if not funcNames[v] then
                local f=getinfo(v,'S')
                funcNames[v]='function '..(f.short_src:match('([^/\\]+)$') or '?')..':'..f.linedefined
            end
            return funcNames[v]
        end
        if kind=='thread' then return '协程 '..(taskPaths[v] or '')..' · '..coroutine.status(v) end
        if kind~='table' then return '<'..kind..'>' end
        if rawequal(v,_G) or rawequal(v,lstg) or rawequal(v,package) or rawequal(v,_editor_class) then return '<全局表>' end
        if rawget(v,'is_class') then return className(v) end
        if isObject(v) then
            if ids[v] then return '#'..ids[v] end
            local ref={}
            refs[ref]=v
            return ref
        end
        if visited[v] then return '↩ '..visited[v] end
        if depth>=32 or budget<=0 then return '… [表已截断]' end
        local result={}
        visited[v]=path
        for k,x in next,v do
            if budget<=0 then result['…']='表已截断';break end
            budget=budget-1
            local name=unique(result,keyName(k))
            result[name]=value(x,path..'.'..name,depth+1)
        end
        return result
    end

    local function reset()
        visited,budget={},4096
    end
    local function collect(t,k,v)
        if k=='(*temporary)' or k=='(temporary)' or (k=='self' and isObject(v)) then return end
        k=unique(t,k)
        t[k]=value(v,k,0)
    end
    local function upvalues(fn)
        local t={}
        for i=1,256 do
            local k,v=getupvalue(fn,i)
            if not k then break end
            collect(t,k,v)
        end
        return next(t) and t
    end

    local function suspended(co,slot)
        if coroutine.status(co)=='dead' then return end
        local stack={}
        for level=0,255 do
            local info=getinfo(co,level,'Sfl')
            if not info then break end
            if info.what~='C' then
                local vars={}
                for i=1,256 do
                    local k,v=getlocal(co,level,i)
                    if not k then break end
                    collect(vars,k,v)
                end
                stack[#stack+1]={at=source(info),vars=vars,up=upvalues(info.func)}
            end
        end
        return {path=taskPaths[co] or tostring(slot),slot=slot,stack=stack}
    end

    function api.beginFrame()
        events,refs={},{}
        eventBytes,overflow=0,false
    end
    function api.install()
        for k,v in next,_G do
            if type(v)=='table' and rawget(v,'is_class') then classNames[v]=k end
        end
        local newTask=task.New
        function task.New(owner,fn)
            local co=newTask(owner,fn)
            if co then
                serial=serial+1
                local caller=coroutine.running()
                local path=caller and taskOwners[caller]==owner and taskPaths[caller]
                taskPaths[co]=(path and path..'.' or '')..serial
                taskOwners[co]=owner
            end
            return co
        end

        -- 构造参数与父子关系不写回 self，不改变工程的属性或对象编号。
        local new=New
        New=function(class,...)
            local owner=task.stack[#task.stack]
            local info=getinfo(2,'f')
            for i=1,256 do
                local k,v=getlocal(2,i)
                if not k then break end
                if k=='self' and isObject(v) then owner=v;break end
            end
            if not isObject(owner) and info then
                for i=1,256 do
                    local k,v=getupvalue(info.func,i)
                    if not k then break end
                    if k=='self' and isObject(v) then owner=v;break end
                end
            end
            local args
            if config.parameters and type(class.init)=='function' then
                reset()
                args={}
                for i=1,select('#',...) do
                    local k=getlocal(class.init,i+1) or '['..i..']'
                    local v=select(i,...)
                    args[unique(args,k)]=value(v,k,0)
                end
            end
            local o=new(class,...)
            if isObject(o) then
                if isObject(owner) and owner~=o then parent[o]=owner end
                if args and next(args) then created[o]=args end
            end
            return o
        end
        lstg.New=New

        -- 探针直接位于原 Lua 作用域末尾，保留同一帧多次迭代及内外层同名变量。
        function __ava_record(line,depth,kind,selfKeys)
            if overflow then return end
            local info=getinfo(2,'Sfl')
            local co=coroutine.running()
            local owner=co and taskOwners[co]
            local vars={}
            reset()
            for i=1,256 do
                local k,v=getlocal(2,i)
                if not k then break end
                if k=='self' and isObject(v) then owner=v end
                collect(vars,k,v)
            end
            if not isObject(owner) then
                for i=1,256 do
                    local k,v=getupvalue(info.func,i)
                    if not k then break end
                    if k=='self' and isObject(v) then owner=v;break end
                end
            end
            if not isObject(owner) then return end
            local up=upvalues(info.func)
            if kind=='local' and not next(vars) and not up then return end
            local touched
            if selfKeys then
                touched={}
                for k in selfKeys:gmatch('%S+') do
                    if k~='task' then touched[k]=value(owner[k],'self.'..k,0) end
                end
            end
            local list=events[owner]
            if not list then list={};events[owner]=list end
            info.currentline=line
            local event={at=source(info),path=co and taskPaths[co],kind=kind,depth=depth,vars=vars,up=up,fields=touched}
            list[#list+1]=event
            -- 异常的大循环也不能让一次采样无限制持有临时表。
            eventBytes=eventBytes+256+32*(4096-budget)
            if eventBytes>32*1024*1024 then overflow=true end
        end
    end

    local native={'ax','ay','dx','dy','omiga','hscale','vscale','layer','img','ani','bound','navi','world','status','pause','ag','maxv','maxvx','maxvy'}
    local function fields(o)
        local t={}
        for _,k in ipairs(native) do
            local v=o[k]
            if v~=nil then t[k]=value(v,k,0) end
        end
        if o.IsLaser or o.IsBentLaser or (GROUP and o.group==GROUP.LASER) or (config.sub and o.w) then t.a,t.b=o.a,o.b end
        for k,v in next,o do
            if k~=1 and k~=2 and k~='task' then
                local name=keyName(k)
                t[name]=value(v,'self.'..name,0)
            end
        end
        return t
    end

    local function addTasks(record,tasks,field)
        if type(tasks)~='table' then return end
        for slot,co in next,tasks do
            if type(co)=='thread' and type(slot)=='number' then
                local item=suspended(co,slot)
                if item then
                    item.field=field
                    record.tasks=record.tasks or {}
                    record.tasks[#record.tasks+1]=item
                end
            end
        end
    end

    function api.encode(objects)
        if overflow then return nil end
        local lines,total={},0
        for ref,o in pairs(refs) do ref['对象']=ids[o] and '#'..ids[o] or '已离场' end
        for i,o in ipairs(objects) do
            local record={events=events[o]}
            if config.parameters then
                reset()
                record.fields=fields(o)
                record.init=created[o]
                addTasks(record,rawget(o,'task'))
                -- THlib 的符卡调度协程挂在 Boss 的子系统上。
                local sys=rawget(o,'_bosssys')
                if type(sys)=='table' then addTasks(record,rawget(sys,'task'),'_bosssys.') end
            end
            local owner=ids[rawget(o,'_master')] or ids[rawget(o,'master')] or ids[parent[o]]
            lines[i]=ids[o]..' '..(owner or 0)..' '..Serialize(record)..'\n'
            total=total+#lines[i]
            if total>64*1024*1024 then return nil end
        end
        return compress(table.concat(lines))
    end
    return api
end
return M
