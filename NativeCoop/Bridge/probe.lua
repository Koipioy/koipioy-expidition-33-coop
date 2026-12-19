-- Optional F9 compatibility report. Only inspect the fixed classes used by the bridge.
local function describe(section, className)
    local path = "/Game/jRPGTemplate/Blueprints/" .. section .. "/" .. className
    local full = path .. "." .. className .. "_C"
    local cls = StaticFindObject(full)
    if not cls:IsValid() then
        LoadAsset(full)
        cls = StaticFindObject(full)
    end
    if not cls:IsValid() then
        print("[NativeCoop] class unavailable " .. className .. "\n")
        return
    end
    local function log(label)
        print("[NativeCoop] " .. className .. " " .. label .. "\n")
    end
    local function inspect(property)
        local key = property:GetFName():ToString()
        local lower = key:lower()
        if lower:find("battlemanager") or lower:find("characterstats") or lower:find("currenthp")
            or lower:find("currentap") or lower:find("initiative") or lower:find("inbattle")
            or lower:find("battlespot") or lower:find("turn") or lower:find("currentcharacter")
            or lower:find("hardcodedname") or lower:find("currentparty") or lower:find("enemyid")
            or lower:find("currentaction") or lower:find("currentbattle") or lower:find("randomstream") then
            log(property:GetClass():GetFName():ToString() .. " " .. key)
        end
    end
    cls:ForEachProperty(inspect)
    cls:ForEachFunction(function(fn)
        local key = fn:GetFName():ToString()
        if key == "SetHP" or key == "SetAP" or key == "IsTurnActive" or key == "IsInBattle" or
            key == "GetBattleManager" or key == "GetCurrentBattleTurnState" or key == "GetIsDead" then
            local fields = {}
            fn:ForEachProperty(function(p)
                local field = p:GetFName():ToString()
                if not field:find("^local_") and not field:find("^CallFunc_")
                    and not field:find("^K2Node_") and not field:find("^Temp_") then
                    fields[#fields+1] = field
                end
            end)
            log("function " .. key .. "(" .. table.concat(fields, ",") .. ")")
        end
    end)
    log("checked")
end

return function()
    for _, class in ipairs({
        {"Basics", "BP_jRPG_Controller_World"},
        {"Components", "AC_jRPG_BattleManager"},
        {"Basics", "BP_jRPG_Character_Battle_Base"},
        {"Components", "AC_jRPG_CharacterBattleStats"},
        {"Basics", "FL_jRPG_CustomFunctionLibrary"},
        {"Basics", "BP_jRPG_GI_Custom"}
    }) do
        local ok, err = pcall(describe, class[1], class[2])
        if not ok then print("[NativeCoop] probe " .. tostring(err) .. "\n") end
    end
end
