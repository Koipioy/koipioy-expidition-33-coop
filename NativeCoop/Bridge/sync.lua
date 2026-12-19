-- The bridge never evaluates network data or accepts object paths or property names.
local Sync = {}

local function finite(n, limit)
    return n and n == n and math.abs(n) <= limit
end

local function fields(s)
    local out = {}
    for v in s:gmatch("%S+") do out[#out + 1] = v end
    return out
end

function Sync.packet(frame)
    local head = frame.map .. " " .. frame.mode
    if frame.mode == "W" then
        local pos, rot, aim = frame.pos, frame.rot, frame.aim
        return string.format("%s %s %.2f %.2f %.2f %.2f %.2f %.2f %.2f %.2f",
            head, frame.pawn, pos.X, pos.Y, pos.Z, rot.Pitch, rot.Yaw, rot.Roll, aim.Pitch, aim.Yaw)
    end
    if frame.mode == "B" then
        local entries = {}
        for key, actor in pairs(frame.actors) do
            entries[#entries + 1] = string.format("%s:%.6f:%.6f:%d:%.6f", key, actor.hp,
                actor.ap, actor.turn, actor.initiative)
        end
        table.sort(entries)
        return head .. " " .. frame.round .. " " .. frame.action .. " " .. table.concat(entries, " ")
    end
    return head
end

-- Construct and validate the entire correction before mutating the local game.
function Sync.correct(frame, data)
    if #data > 4096 then return false end
    local f = fields(data)
    if f[1] ~= frame.map or f[2] ~= frame.mode then return false end
    if frame.mode == "W" then
        if #f ~= 11 or f[3] ~= frame.pawn then return false end
        for i = 4, 11 do
            f[i] = tonumber(f[i])
            if not finite(f[i], i < 7 and 100000000 or 3600) then return false end
        end
        local pos = frame.pos
        local d2 = (f[4]-pos.X)^2 + (f[5]-pos.Y)^2 + (f[6]-pos.Z)^2
        -- Do not teleport through level loads, scripted travel or large mismatches.
        if d2 > 2500^2 then return false end
        if d2 > 12^2 or math.abs((f[8]-frame.rot.Yaw+180)%360-180) > 5 then
            frame.actor:K2_SetActorLocationAndRotation(
                {X=f[4], Y=f[5], Z=f[6]}, {Pitch=f[7], Yaw=f[8], Roll=f[9]}, false, {}, true)
        end
        frame.pc:SetControlRotation({Pitch=f[10], Yaw=f[11], Roll=0})
        return true
    end
    if frame.mode ~= "B" or #f < 5 or #f > 36 or tonumber(f[3]) ~= frame.round
        or f[4] ~= frame.action or frame.action == "wait:-:-:0" then return false end
    local changes = {}
    for i = 5, #f do
        local id, hp, ap, turn, initiative =
            f[i]:match("^([%w_.%-]+):([%d.]+):([%d.]+):([01]):([%d.%-]+)$")
        local actor = frame.actors[id]
        hp, ap, initiative = tonumber(hp), tonumber(ap), tonumber(initiative)
        if not actor or changes[id] or not finite(hp, 2147483647) or not finite(ap, 999)
            or not finite(initiative, 10000000)
            or (hp == 0) ~= (actor.hp == 0) or tonumber(turn) ~= actor.turn then return false end
        changes[id] = {hp=hp, ap=ap, initiative=initiative}
    end
    for id in pairs(frame.actors) do if not changes[id] then return false end end
    for id, change in pairs(changes) do
        local actor = frame.actors[id]
        -- A zero-HP row can be a dummy or an actor waiting for the game to handle a KO.
        if actor.hp > 0 then
            if math.abs(actor.hp-change.hp) > 0.00001 then actor.stats.CurrentHP = change.hp end
            if math.abs(actor.ap-change.ap) > 0.00001 then actor.stats.CurrentAP = change.ap end
            if math.abs(actor.initiative-change.initiative) > 0.001 then
                actor.stats.CurrentInitiative = change.initiative
            end
        end
    end
    return true
end

return Sync
