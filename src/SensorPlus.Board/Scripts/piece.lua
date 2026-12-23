-- Sensor Plus, one piece of the dashboard: reads the measures, smooths them, writes the variables the meters use.
local GB = 1024 * 1024 * 1024
local WHITE = {255, 255, 255}
local main, pale, warm, hotc
local feeds, watch, hottest, last, words = {}, {}, {}, {}, {}
local calm, period = 0, 200
local turn, readings, moving = 0, 0, true
local clock, days, months, host, changed, titled = false, {}, {}, '', false, false

local function split(s, by)
  local t = {}
  for x in (s .. by):gmatch('(.-)' .. by:gsub('%p', '%%%0')) do t[#t + 1] = x end
  return t
end

local function mix(a, b, t)
  return {a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t}
end

local function heat(t)
  if t < 60 then return mix(main, pale, math.max(0, t - 30) / 60) end
  if t < 78 then return mix(pale, warm, (t - 60) / 18) end
  return mix(warm, hotc, math.min(1, (t - 78) / 14))
end

local function rgb(c)
  return string.format('%d,%d,%d', math.floor(c[1] + .5), math.floor(c[2] + .5), math.floor(c[3] + .5))
end

local function set(name, value)
  value = tostring(value)
  if last[name] ~= value then
    last[name] = value
    SKIN:Bang('!SetVariable', name, value)
    changed = true
  end
end

function Initialize()
  local o = function(n) return SELF:GetOption(n) end
  local colour = function(n) local t = split(o(n), ','); return {tonumber(t[1]), tonumber(t[2]), tonumber(t[3])} end
  period = SELF:GetNumberOption('Period', 200)
  main, pale, warm, hotc = colour('Main'), colour('Pale'), colour('Warm'), colour('Hot')
  words = {free = o('Free'), closed = o('Closed'), alarm = o('Alarm')}
  -- name|source|min|max|tone|decimals|unit
  local i = 1
  while o('Feed' .. i) ~= '' do
    local p = split(o('Feed' .. i), '|')
    local f = {name = p[1], source = p[2], min = tonumber(p[3]), max = tonumber(p[4]), tone = p[5], decimals = tonumber(p[6]), unit = p[7]:gsub('_', ' ')}
    f.value, f.total = SKIN:GetMeasure('M' .. f.name), SKIN:GetMeasure('T' .. f.name)
    f.alarm, f.there = SKIN:GetMeasure('A' .. f.name), SKIN:GetMeasure('N' .. f.name)
    feeds[#feeds + 1] = f
    feeds[f.name] = f
    i = i + 1
  end
  i = 1
  while o('Watch' .. i) ~= '' do
    watch[i] = {measure = SKIN:GetMeasure('W' .. i), label = o('Watch' .. i)}
    i = i + 1
  end
  for _, x in ipairs(split(o('Hottest'), ';')) do
    local p = split(x, '|')
    if p[2] then hottest[#hottest + 1] = {feeds[p[1]], tonumber(p[2])} end
  end
  titled = #hottest > 0
  clock = o('Clock') == '1'
  days, months = split(o('Days'), '|'), split(o('Months'), '|')
  host = SKIN:ReplaceVariables('%COMPUTERNAME%')
end

local function room(b)
  local g = b / GB
  if g >= 1000 then return string.format('%.1f TB ', g / 1024) .. words.free end
  return string.format('%.0f GB ', g) .. words.free
end

local function big(v)
  local steps, i = {'', 'k', 'M', 'G', 'T'}, 1
  while v >= 1000 and i < 5 do v, i = v / 1000, i + 1 end
  return string.format(i == 1 and '%.0f' or '%.1f', v), steps[i]
end

local function follow(f)
  local v, part, text = f.value:GetValue(), 0, nil
  local there = not f.there or f.there:GetStringValue() ~= ''
  local a = f.now
  -- a change too small to be seen is not worth an animation: every step draws the whole piece again
  local near = (f.source == 'ram' or f.source == 'share' or f.source == 'drive') and GB / 10 or (f.max - f.min) / 80
  if not a or calm > 0 or math.abs(v - a) < near then a = v else a = a + (v - a) * .6 end
  f.now = a
  moving = moving or a ~= v
  local number
  if f.source == 'sensor' then
    part = (a - f.min) / (f.max - f.min)
    if f.unit == ' B' or f.unit == ' B/s' then
      local n, step = big(a)
      number, text = n, n .. ' ' .. step .. f.unit:sub(2)
    else
      number = string.format('%.' .. f.decimals .. 'f', a)
      if number:match('^%-0%.?0*$') then number = number:sub(2) end
      text = number .. f.unit
    end
  else
    local all = f.total:GetValue()
    there = there and all > 0
    if f.source == 'drive' then
      part = all > 0 and 1 - a / all or 0
      number = string.format('%.0f%%', part * 100)
      text = all > 0 and room(a) or '--'
    else
      part = all > 0 and a / all or 0
      number = string.format('%.1f', a / GB)
      text = number .. ' GB'
    end
  end
  part = there and math.max(0, math.min(1, part)) or 0
  local c
  if f.tone == 'heat' then c = heat(20 + part * 80)
  elseif f.tone == 'full' then c = part >= .9 and warm or mix(main, pale, .3)
  else c = mix(main, pale, .15 + part * .6) end
  if f.alarm and f.alarm:GetValue() > 0 then
    moving = true
    c = mix(hotc, pale, .25 + .25 * math.sin(os.clock() * 6))
  end
  f.part, f.there_now = part, there
  set(f.name .. 'P', string.format('%.3f', part))
  set(f.name .. 'T', there and text or '--')
  set(f.name .. 'V', there and number or '--')
  set(f.name .. 'C', rgb(c))
  set(f.name .. 'N', rgb(mix(c, WHITE, .25)))
end

function Update()
  -- the program writes Calm while a game runs: seconds between two looks, and no animation in between
  calm = tonumber(SKIN:GetVariable('Calm')) or 0
  local every = math.max(1, math.floor((calm > 0 and calm or 1) * 1000 / period + .5))
  local fresh = turn % every == 0 or turn > every
  turn = fresh and 1 or turn + 1
  if fresh then
    -- the measures are read here and only here
    SKIN:Bang('!UpdateMeasureGroup', 'Data')
    if readings % 10 == 0 then SKIN:Bang('!UpdateMeasureGroup', 'Slow') end
    readings = readings + 1
  elseif calm > 0 or not moving then
    return 0
  end
  moving = false
  changed = false
  for _, f in ipairs(feeds) do follow(f) end
  if titled then
    local top, on = 0, false
    for _, h in ipairs(hottest) do
      if h[1].there_now then top = math.max(top, h[1].now + h[2]) end
    end
    -- a PC without readable temperatures is not a program that is closed
    for _, f in ipairs(feeds) do on = on or (f.source == 'sensor' and f.there_now) end
    local hot, title, glow = heat(top), on and host or words.closed:upper(), 255
    for _, w in ipairs(watch) do
      if w.measure:GetValue() > 0 then
        hot, title = hotc, words.alarm .. ' ' .. w.label
        moving = true
        glow = math.floor(150 + 105 * math.sin(os.clock() * 6))
        break
      end
    end
    set('hot', rgb(hot))
    set('rim', rgb(mix(hot, WHITE, .38)))
    set('glow', glow)
    set('title', title)
  end
  if clock then
    local t = os.date('*t')
    set('time', string.format('%02d:%02d', t.hour, t.min))
    set('date', days[t.wday] .. ' ' .. t.day .. ' ' .. months[t.month] .. ' ' .. t.year)
  end
  if changed then
    SKIN:Bang('!UpdateMeterGroup', 'Live')
    SKIN:Bang('!Redraw')
  end
  return 0
end
