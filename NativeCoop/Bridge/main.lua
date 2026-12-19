local Helpers = require("UEHelpers")
local Sync = require("sync")
local Config = require("bridge_config")
local probe = require("probe")
local folder, guest = Config.folder, Config.role == "join"
local armed, pending, tick, lastApplied = false, false, 0, 0
local previous, controller, manager, roster, rosterTick = "", nil, nil, nil, 0

local function valid(object)
    return object and object:IsValid()
end

local function name(object)
    return object:GetFName():ToString()
end

local function battle(world, map)
    if not roster or tick - rosterTick >= 12 then
        roster = FindAllOf("BP_jRPG_Character_Battle_Base_C") or {}
        rosterTick = tick
    end
    local actors = {}
    for _, actor in ipairs(roster) do
        if valid(actor) and actor:GetWorld():GetAddress() == world:GetAddress()
            and valid(actor.BattleManagerReference)
            and actor.BattleManagerReference:GetAddress() == manager:GetAddress() then
            local index = actor.BattleSpotIndex
            local turn = actor.IsTurnActive
            local stats = actor.AC_jRPG_CharacterStats
            if not valid(stats) or type(index) ~= "number" or index < 0 or type(turn) ~= "boolean" then
                return nil, "unrecognized battle properties"
            end
            local id = name(actor:GetClass()) .. "." .. index .. "." .. stats.CharacterHardcodedName:ToString()
            if actors[id] then return nil, "ambiguous battle slot" end
            actors[id] = {stats=stats, hp=stats.CurrentHP, ap=stats.CurrentAP,
                initiative=stats.CurrentInitiative, turn=turn and 1 or 0}
        end
    end
    if not next(actors) then return nil, "waiting for battle actors" end
    return {mode="B", map=map, actors=actors, round=manager.TurnCount}
end

local function capture()
    local gi = Helpers.GetGameInstance()
    if not valid(gi) then return nil, "waiting for game" end
    local world = gi:GetWorld()
    if not valid(world) then return nil, "waiting for map" end
    local map = name(world)
    if not valid(controller) or controller:GetWorld():GetAddress() ~= world:GetAddress() then
        controller = Helpers.GetGameplayStatics():GetPlayerController(world, 0)
        manager, roster = nil, nil
    end
    if not valid(controller) then return nil, "loading " .. map end
    local label = map .. " " .. name(controller:GetClass())
    if not armed then return nil, "standby " .. label end
    if name(controller:GetClass()) ~= "BP_jRPG_Controller_World_C" then
        return nil, "waiting for world " .. label
    end
    local inBattle = controller:IsInBattle()
    if inBattle == true then
        manager = controller.AC_jRPG_BattleManager
        if not valid(manager) then return nil, "waiting for battle manager" end
        return battle(world, map)
    end
    if inBattle ~= false then return nil, "unknown battle phase" end
    roster = nil
    local pawn = controller.Pawn
    if not valid(pawn) then return nil, "waiting for pawn" end
    local leader = name(pawn:GetClass()) .. "." .. gi.CurrentCharacterWorld:ToString()
    return {mode="W", map=map, actor=pawn, pawn=leader, pc=controller,
        pos=pawn:K2_GetActorLocation(), rot=pawn:K2_GetActorRotation(), aim=controller:GetControlRotation()}
end

local function report(text)
    if previous ~= text then
        print("[NativeCoop] " .. text .. "\n")
        previous = text
    end
end

local function publish(data)
    local file = io.open(folder .. "state.txt", "wb")
    if not file then return end
    file:write(tick, " ", data, " ", tick, "\n")
    file:close()
end

local function update()
    tick = tick + 1
    local frame, message = capture()
    if not frame then
        if armed or tick == 1 or tick % 20 == 0 then publish("idle") end
        return report(message)
    end
    publish(Sync.packet(frame))
    if guest then
        local file = io.open(folder .. "target.txt", "rb")
        if file then
            local line = file:read(4200) or ""
            file:close()
            local stamp, ack, data = line:match("^(%d+) (%d+) ([^\r\n]+)\n$")
            ack = tonumber(ack)
            -- Accept only a correction for a recent, previously unacknowledged local frame.
            if ack and ack > lastApplied and ack <= tick and tick-ack <= 6
                and math.abs(os.time()-tonumber(stamp)) <= 1 then
                lastApplied = ack
                if not Sync.correct(frame, data) then return report("correction rejected") end
            end
        end
    end
    report(Config.role .. " " .. frame.map .. " " .. frame.mode)
end

RegisterKeyBind(Key.F8, function()
    ExecuteInGameThread(function()
        armed = not armed
        lastApplied = tick
        if not armed then
            tick = tick + 1
            publish("idle")
        end
        report(armed and "armed" or "standby")
    end)
end)

RegisterKeyBind(Key.F9, function()
    if not armed then ExecuteInGameThread(probe) end
end)

print("[NativeCoop] ready, F8 toggles synchronization\n")
LoopAsync(50, function()
    if pending then return false end
    pending = true
    ExecuteInGameThread(function()
        local ok, err = pcall(update)
        if not ok then
            publish("idle")
            report("paused " .. tostring(err))
        end
        pending = false
    end)
    return false
end)
