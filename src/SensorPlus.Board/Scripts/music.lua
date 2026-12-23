-- Sensor Plus, music bars: measured and drawn only while something plays, and never while a game runs.
local bands, quiet, hidden, turn = {}, false, false, 0

function Initialize()
  for i = 1, SELF:GetNumberOption('Bars', 44) do bands[i] = SKIN:GetMeasure('Band' .. i) end
end

function Update()
  if (tonumber(SKIN:GetVariable('Calm')) or 0) > 0 then
    if not hidden then
      hidden = true
      SKIN:Bang('!HideMeterGroup', 'Bars')
      SKIN:Bang('!Redraw')
    end
    return 0
  end
  if hidden then
    hidden, quiet = false, false
    SKIN:Bang('!ShowMeterGroup', 'Bars')
  end
  -- in the silence it listens five times a second
  turn = turn + 1
  if quiet and turn % 5 ~= 0 then return 0 end
  SKIN:Bang('!UpdateMeasureGroup', 'Audio')
  local top = 0
  for _, b in ipairs(bands) do top = math.max(top, b:GetValue()) end
  local silent = top < .01
  if not (silent and quiet) then
    SKIN:Bang('!UpdateMeterGroup', 'Bars')
    SKIN:Bang('!Redraw')
  end
  quiet = silent
  return top
end
