-- Sensor Plus, blades: part of a turn (0..1), at a pace proportional to the measured speed. A fan that stands still draws nothing.
local speed, angle, before, blades, meter = nil, 0, nil, 7, ''

function Initialize()
  speed = SKIN:GetMeasure(SELF:GetOption('Speed'))
  blades = SELF:GetNumberOption('Blades', 7)
  meter = SELF:GetOption('Meter')
end

function Update()
  local t = os.clock()
  local step = before and math.min(.2, math.max(0, t - before)) or 0
  before = t
  local rpm = speed:GetValue()
  if rpm <= 0 or (tonumber(SKIN:GetVariable('Calm')) or 0) > 0 then return angle end
  -- 1000 rpm look like 0.3 turns a second; never so fast that the blades seem to turn back
  angle = (angle + math.min(rpm / 1000 * .3 * step, .4 / blades)) % 1
  SKIN:Bang('!UpdateMeter', meter)
  SKIN:Bang('!Redraw')
  return angle
end
