-- 使用宿主真实 Linput.lua，验证不录像预览的按键、边沿和录制/回放隔离。
local game=assert(arg[1], '需要原生应用内的 game 目录')
local bridge=assert(arg[2], '需要 NativeDebug/input.lua 路径')
local held,recording,replaying,network={},false,false,false
local count,recorded=0,0
local function check(value,message) assert(value,message);count=count+1 end
setting={keys={left=37,up=38,right=39,down=40,shoot=90,slow=16,spell=88,special=67}}
KEY={CTRL=17};lstg={var={__input_version=2}};stage={}
GetKeyState=function(key) return held[key]==true end
ext={replay={IsRecording=function() return recording end,IsReplay=function() return replaying end}}
GameNet={host=function() return network end,active=function() return network end,
    readKeys=function(state) for key in pairs(state) do state[key]=nil end;state.down=true end}
SaveResume={readInput=function() return false end}
replayWriter={Record=function() recorded=recorded+1 end}
replayReader={Next=function(_,state) for key in pairs(state) do state[key]=nil end;state.left=true end}
dofile(game..'/THlib/lib/Linput.lua')
held[39]=true;GetInput()
check(not KeyIsDown('right'), '宿主原输入未复现不录像场景的问题')
dofile(bridge).install()
for _,direction in ipairs({{'left',37},{'right',39},{'up',38},{'down',40}}) do
    held={};GetInput();held[direction[2]]=true;GetInput()
    check(KeyIsDown(direction[1]) and KeyIsPressed(direction[1]), '方向键按下/边沿：'..direction[1])
    GetInput();check(KeyIsDown(direction[1]) and not KeyIsPressed(direction[1]), '持续按住：'..direction[1])
    held={};GetInput();check(not KeyIsDown(direction[1]), '松开方向键：'..direction[1])
end
held={[37]=true,[38]=true,[90]=true,[16]=true};GetInput()
check(KeyIsDown('left') and KeyIsDown('up') and KeyIsDown('shoot') and KeyIsDown('slow'), '斜向/射击/低速组合')
held={[105]=true};GetInput();check(KeyIsDown('right') and KeyIsDown('up'), '数字小键盘方向组合')
AndroidInput={readMovement=function(state) state.touch_x=10;state.touch_y=20 end}
GetInput();check(KeyState.touch_x==10 and KeyState.touch_y==20, '预览触控输入')
lstg.var.__input_version=1;GetInput();check(KeyState.touch_x==nil and KeyState.touch_y==nil, '触控目标释放')
recording=true;held={[39]=true};GetInput()
check(recorded==1 and KeyIsDown('right'), '原录制分支被改变')
recording=false;replaying=true;GetInput()
check(KeyIsDown('left') and not KeyIsDown('right'), '物理键覆盖了录像输入')
replaying=false;network=true;GetInput()
check(KeyIsDown('down') and not KeyIsDown('right'), '物理键覆盖了联机输入')
print('PASS: '..count..' native debug input checks')
