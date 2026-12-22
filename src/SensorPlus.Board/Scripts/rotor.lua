-- Sensor Plus, blades: part of a turn (0..1), at a pace proportional to the measured speed.
local speed, angle, before, blades = nil, 0, nil, 7

function Initialize()
  speed = SKIN:GetMeasure(SELF:GetOption('Speed'))
  blades = SELF:GetNumberOption('Blades', 7)
end

function Update()
  local t = os.clock()
  local step = before and math.min(.2, math.max(0, t - before)) or 0
  before = t
  -- 1000 rpm look like 0.3 turns a second; never so fast that the blades seem to turn back
  local turns = speed:GetValue() / 1000 * .3 * step
  angle = (angle + math.min(turns, .4 / blades)) % 1
  return angle
end
