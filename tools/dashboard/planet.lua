-- Sensor Plus, planet panel: reads the measures, smooths them, writes the variables the meters use.
local ICE, PALE, AMB, RED, WHITE = {33,150,243}, {150,225,255}, {255,170,60}, {255,70,60}, {255,255,255}
local SWEEP = math.rad(110)
local GB = 1024 * 1024 * 1024
local m, now, last, words = {}, {}, {}, {}
local host = ''

local function mix(a, b, t)
  return {a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t}
end

local function heat(t)
  if t < 60 then return mix(ICE, PALE, math.max(0, t - 30) / 60) end
  if t < 78 then return mix(PALE, AMB, (t - 60) / 18) end
  return mix(AMB, RED, math.min(1, (t - 78) / 14))
end

local function rgb(c)
  return string.format('%d,%d,%d', math.floor(c[1] + .5), math.floor(c[2] + .5), math.floor(c[3] + .5))
end

local function clamp(v, a, b) return math.max(a, math.min(b, v)) end

function Initialize()
  for _, n in ipairs({'CpuTemp', 'GpuTemp', 'CpuLoad', 'GpuLoad', 'CpuPower', 'GpuPower', 'VramUsed', 'VramTotal', 'RamUsed', 'RamTotal', 'CpuAlarm', 'GpuAlarm', 'Fan1Alarm', 'Fan2Alarm'}) do
    m[n] = SKIN:GetMeasure(n)
  end
  for i = 1, 6 do
    for _, n in ipairs({'DiskFree', 'DiskTotal', 'DiskTemp'}) do m[n .. i] = SKIN:GetMeasure(n .. i) end
  end
  host = SKIN:ReplaceVariables('%COMPUTERNAME%')
  for _, n in ipairs({'Free', 'Closed', 'Alarm'}) do words[n] = SKIN:GetVariable(n) end
  words.Fan1, words.Fan2 = SKIN:GetVariable('Fan1Name'), SKIN:GetVariable('Fan2Name')
end

-- moves towards the measured value a little at every update; stops when it gets there
local function smooth(n, near)
  local v = m[n]:GetValue()
  local a = now[n]
  if not a or math.abs(v - a) < near then a = v else a = a + (v - a) * .14 end
  now[n] = a
  return a
end

local changed
local function set(name, value)
  value = tostring(value)
  if last[name] ~= value then
    last[name] = value
    SKIN:Bang('!SetVariable', name, value)
    changed = true
  end
end

local function sweep(sign, part)
  return string.format('%.4f', sign * math.max(.002, SWEEP * clamp(part, 0, 1)))
end

local function space(b)
  local g = b / GB
  if g >= 1000 then return string.format('%.1f TB ', g / 1024) .. words.Free end
  return string.format('%.0f GB ', g) .. words.Free
end

function Update()
  changed = false
  local hottest = 0
  for i, k in ipairs({'Cpu', 'Gpu'}) do
    local low, sign = k:lower(), i == 1 and 1 or -1
    local on = m[k .. 'Temp']:GetValue() > 0 -- 0: Sensor Plus is closed
    local t, l, w = smooth(k .. 'Temp', .05), smooth(k .. 'Load', .1), smooth(k .. 'Power', .2)
    local c = heat(t)
    hottest = math.max(hottest, k == 'Gpu' and on and t + 8 or t)
    set(low .. 'C', rgb(c))
    set(low .. 'N', rgb(mix(c, WHITE, .25)))
    set(low .. 'T', on and string.format('%.0f', t) or '--')
    set(low .. 'TA', sweep(sign, on and (t - 20) / 80 or 0))
    set(low .. 'LA', sweep(sign, on and l / 100 or 0))
    set(low .. 'Line', on and string.format('%.0f%%   %.0f W', l, w) or words.Closed)
  end
  local hot, title, glow = heat(hottest), host, 255
  for _, k in ipairs({'Cpu', 'Gpu', 'Fan1', 'Fan2'}) do
    local a = m[k .. 'Alarm']
    if a and a:GetValue() > 0 then
      hot, title = RED, words.Alarm .. ' ' .. (words[k] or k):upper()
      glow = math.floor(150 + 105 * math.sin(os.clock() * 6))
      break
    end
  end
  set('hot', rgb(hot))
  set('rim', rgb(mix(hot, WHITE, .38)))
  set('glow', glow)
  set('title', title)
  for _, k in ipairs({'Ram', 'Vram'}) do
    local u, a = smooth(k .. 'Used', GB / 100), m[k .. 'Total']:GetValue()
    set(k:lower() .. 'W', a > 0 and math.floor(20 + math.max(8, 130 * clamp(u / a, 0, 1)) + .5) or 28)
    set(k:lower() .. 'T', a > 0 and string.format('%.1f GB', u / GB) or '--')
  end
  for i = 1, 6 do if m['DiskFree' .. i] then
    local free, all, t = m['DiskFree' .. i]:GetValue(), m['DiskTotal' .. i]:GetValue(), m['DiskTemp' .. i]:GetValue()
    local used = all > 0 and 1 - free / all or 0
    local c, d = heat(t), 'd' .. i
    set(d .. 'C', rgb(c))
    set(d .. 'R', rgb(used >= .9 and AMB or c))
    set(d .. 'A', string.format('%.4f', math.max(.002, 2 * math.pi * used)))
    set(d .. 'T', t > 0 and string.format('%.0f°', t) or string.format('%.0f%%', used * 100))
    set(d .. 'F', all > 0 and space(free) or '--')
  end end
  if changed then
    SKIN:Bang('!UpdateMeter', '*')
    SKIN:Bang('!Redraw')
  end
  return 0
end
