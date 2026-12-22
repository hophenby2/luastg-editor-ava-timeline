-- 不录像的编辑器预览也需要更新 KeyState；原框架只更新录制、回放和联机输入。
local T={}
function T.install()
    local original=GetInput
    function GetInput()
        local previousShoot=KeyIsDown('shoot')
        original()
        if ext.replay.IsRecording() or ext.replay.IsReplay() or (GameNet and GameNet.active()) then return end
        local keys=setting.keys
        for action,key in pairs(keys) do KeyState[action]=GetKeyState(key) end
        local pad={GetKeyState(97),GetKeyState(99),GetKeyState(103),GetKeyState(105)}
        KeyState.left=KeyState.left or pad[1] or pad[3] or GetKeyState(100)
        KeyState.right=KeyState.right or pad[2] or pad[4] or GetKeyState(102)
        KeyState.up=KeyState.up or pad[3] or pad[4] or GetKeyState(104)
        KeyState.down=KeyState.down or pad[1] or pad[2] or GetKeyState(98)
        if not GetKeyState(keys.shoot) and GetKeyState(KEY.CTRL) then KeyState.shoot=not previousShoot end
        KeyState.touch_x,KeyState.touch_y,KeyState.touch_unlimited=nil,nil,nil
        if AndroidInput and lstg.var.__input_version==2 then AndroidInput.readMovement(KeyState) end
    end
end
return T
