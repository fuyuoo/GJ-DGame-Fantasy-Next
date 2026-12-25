// 策划版规则对照工具：只读运行策划版 src/model.js，把一批局面执行一条操作前后的状态导出成 JSON，供 Headless 逐项比对。
// 用法与数据格式见 GameHeadless/README.md「策划版规则对照」。
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import vm from 'node:vm';

const TOOLS = { dryer: 1601, butterfly: 1602, magnet: 1603 };
const TOOL_CHAINS = { dryer: 20, butterfly: 21, magnet: 22 };
const TOOL_NAMES = Object.fromEntries(Object.entries(TOOLS).map(([name, id]) => [id, name]));
const LETTERS = '?ENBHDMR';
const KINDS = { 普通产品: 'Product', 发射器: 'Emitter', 前置物: 'Prerequisite', 资源棋子: 'Resource' };
const DISPOSALS = { 出售: 'Sell', 删除: 'Delete', 不可处置: 'None' };
const RESOURCES = { 体力: 'Stamina', 金币: 'Gold', 钻石: 'Diamond', 棋子: 'Piece' };
const MODES = { 手动: 'Manual', 自动: 'Auto' };
const MASK = (1n << 64n) - 1n;
const INCREMENT = 0x9E3779B97F4A7C15n;

/** 工程的随机流，与共享核心 MergeRandom.ForCommand(种子, 序号).Next(上限) 相同。 */
function projectStream(seed, sequence) {
  const starting = state => () => {
    state = (state + INCREMENT) & MASK;
    let z = state;
    z = ((z ^ (z >> 30n)) * 0xBF58476D1CE4E5B9n) & MASK;
    z = ((z ^ (z >> 27n)) * 0x94D049BB133111EBn) & MASK;
    return z ^ (z >> 31n);
  };
  const mixed = starting(BigInt.asUintN(64, BigInt(seed)))() ^ ((BigInt(sequence) * INCREMENT) & MASK);
  const next = starting(mixed);
  return bound => Number(next() % BigInt(bound));
}

const fail = message => { throw new Error(message); };
const named = (table, key) => table[key] ?? fail(`策划版出现未知的取值：${key}`);
/** 道具编号互换：普通棋子原样返回。 */
const toPlanner = id => TOOL_NAMES[id] ?? id;
const toProject = id => TOOLS[id] ?? id;
/** 事件里的道具名逐层换成工程编号。type、variant 是事件名和效果种类，不是棋子，会和道具重名。 */
const mapped = value => Array.isArray(value) ? value.map(mapped)
  : value && typeof value === 'object' ? Object.fromEntries(Object.entries(value).map(([key, item]) =>
    [key, key === 'type' || key === 'variant' ? item : mapped(item)]))
  : toProject(value);

/** 在没有 require、process 的独立上下文里装载策划版规则；它自己的随机流换成工程的算法。 */
function loadPlanner(directory) {
  const source = readFileSync(join(directory, 'src/model.js'), 'utf8');
  const declaration = /\bfunction stream\(/g;
  if (source.match(declaration)?.length !== 1)
    fail('src/model.js 里应当正好有一个 stream 随机流函数，策划版可能已改动，请先核对随机流的写法');
  const sandbox = vm.createContext({ module: {}, projectStream }, { codeGeneration: { strings: false, wasm: false } });
  vm.runInContext(source.replace(declaration, 'function stream(seed,n){return projectStream(seed,n)}\n  function plannerStream('),
    sandbox, { filename: 'model.js' });
  const read = name => JSON.parse(readFileSync(join(directory, 'config', name), 'utf8'));
  const config = read('unity.json');
  config.days.push(...read('rhythm.json'));
  return {
    createGame: sandbox.module.exports, config, plan: read('planning.json'),
    source: { file: 'src/model.js', sha256: createHash('sha256').update(source).digest('hex') }
  };
}

const rewards = list => list.map(([type, piece, count]) => ({ type: named(RESOURCES, type), piece: toProject(piece), count }));

/** 可变需求的候选。第 5 天第一单的 1003、303 写死在策划版换天规则里，配置里没有。 */
const choices = (day, index, order) => order.bagChoices ?? (day === 5 && index === 0 ? [1003, 303] : []);

const exportDays = days => days.map(({ day, orders, rewards: reward }) => ({
  day, rewards: rewards(reward),
  orders: orders.map((order, index) => ({
    id: order.id, need: order.need, after: order.afterOrder ?? 0, firstNeedChoices: choices(day, index, order),
    rewards: rewards(order.rewards)
  }))
}));

const exportPieces = config => [
  ...Object.values(config.pieces).map(piece => ({
    id: piece.id, kind: named(KINDS, piece.type), level: piece.level, chain: piece.chain, next: piece.next,
    disposal: named(DISPOSALS, piece.sell), sellPrice: piece.price, shopPrice: piece.shop, bubblePrice: piece.bubble,
    // 掉落项第三列：0 为普通掉落，其余为气泡。
    drops: piece.drops.map(([id, weight, bubble]) => [id, weight, bubble ? 1 : 0]),
    resource: piece.currency ? { type: named(RESOURCES, piece.currency), value: piece.value } : null,
    emitter: piece.mode ? {
      mode: named(MODES, piece.mode), bag: piece.bag, uses: piece.uses, layers: piece.layers, chargeSeconds: piece.charge,
      skipFactor: piece.factor, spent: piece.spent ?? 0
    } : null
  })),
  ...Object.entries(TOOLS).map(([name, id]) => ({
    id, kind: 'Tool', level: 1, chain: TOOL_CHAINS[name], next: 0, disposal: 'None', sellPrice: 0, shopPrice: 0,
    bubblePrice: 0, drops: [], resource: null, emitter: null
  }))
];

/** 应援参数。每日上限和“必须有缺件”写在策划版每天的配置里，这里收成一份；后者须从某天起一直有。 */
function exportAssist(assist, days) {
  const needing = days.filter(day => day.assistNeedsOrder).map(day => day.day);
  const from = needing[0] ?? days.length + 1;
  if (days.some(day => day.day >= from !== !!day.assistNeedsOrder)) fail('assistNeedsOrder 不是从某一天起一直有');
  const weighted = (values, weights) => values.map((value, i) => [value, weights[i]]);
  return {
    unlockDay: assist.unlockDay, firstTarget: assist.firstTarget, target: assist.target, firstCount: assist.firstCount,
    firstTools: assist.firstTools.map(toProject),
    // 顺序同 model.js 的 tools，抽取按这个顺序累加权重。
    toolWeights: Object.keys(TOOLS).map(name => [TOOLS[name], assist.toolWeights[name]]),
    counts: weighted(assist.count, assist.countWeights), levels: weighted(assist.levels, assist.levelWeights),
    dayLimits: days.filter(day => day.assistLimit != null).map(day => [day.day, day.assistLimit]), needMissingFromDay: from
  };
}

/** 「303N 0E …」写法的一行或多行格子 → 策划版的格子。 */
function parseCells(rows) {
  return rows.join(' ').split(' ').map(token => {
    const state = LETTERS.indexOf(token.at(-1));
    return state > 0 ? { id: toPlanner(Number(token.slice(0, -1))), state } : fail(`格子写法不对：${token}`);
  });
}

function snapshot(game, width, extra) {
  const { S } = game;
  const cells = S.cells.map(cell => `${toProject(cell.id)}${LETTERS[cell.state]}`);
  const active = game.open().map(order => order.id);
  const { protectedIds, bagSlots, missing } = game.reserve();
  return {
    day: S.day, stamina: S.money.体力, gold: S.money.金币, diamond: S.money.钻石,
    board: Array.from({ length: cells.length / width }, (_, row) => cells.slice(row * width, (row + 1) * width).join(' ')),
    bag: S.bag.map(toProject), depot: S.depot.map(toProject),
    orders: game.daily().orders.map(order => ({
      id: order.id, state: S.orders.includes(order.id) ? 'done' : active.includes(order.id) ? 'active' : 'waiting',
      need: order.need, gold: order.rewards[0][2]
    })),
    reserve: { cells: [...protectedIds], bag: [...bagSlots], missing: missing.map(item => [toProject(item.id), item.order]) },
    assist: { stars: S.assist, target: game.assistTarget(), boxes: S.assistHistory.length, today: S.metrics[S.day - 1].assist },
    ...(extra ? { extra: mapped(extra(S)) } : {})
  };
}

function runScene(planner, scene, { extra, quiet } = {}) {
  const { config } = planner;
  const plan = { ...planner.plan, ...scene.plan };
  const days = scene.days ?? config.days;
  const game = planner.createGame({ ...config, days, seed: scene.seed }, plan, undefined, scene.time);
  const { S } = game;
  // 摆局面：没写的项保持开局值。
  Object.assign(S, {
    seq: scene.sequence - 1, day: scene.day, cells: parseCells(scene.board), bag: (scene.bag ?? []).map(toPlanner),
    depot: (scene.depot ?? []).map(toPlanner), orders: [...(scene.done ?? [])], delivery: (scene.done ?? []).length
  });
  if (S.cells.length !== config.width * config.height) fail(`${scene.name}：格子数不对`);
  if (scene.day === 5) [S.openingItem, S.day5Bag] = scene.firstNeeds;
  if (scene.assist) {
    const { stars, boxes, today = 0 } = scene.assist;
    S.assist = stars;
    S.assistHistory = Array.from({ length: boxes }, () => ({}));
    S.metrics[scene.day - 1].assist = today;
  }
  scene.prepare?.(S);

  const before = snapshot(game, config.width, extra);
  const { type, ...args } = scene.operation;
  // 除道具外，操作参数是格子下标、订单号和数量，与道具编号不会相同。
  const result = game.submit(type, args, scene.time);
  if (!quiet) console.error(`${result.ok ? '通过' : '拒绝'} ${scene.name}${result.ok ? '' : `：${result.reason}`}`);
  return {
    name: scene.name, seed: scene.seed, sequence: scene.sequence, time: scene.time,
    plan: { orderLimit: plan.orderLimit, orderGoldPerLevelOne: plan.orderGoldPerLevelOne, ...scene.plan,
      ...(scene.plan?.assist ? { assist: exportAssist(plan.assist, days) } : {}) },
    ...(scene.days ? { days: exportDays(scene.days) } : {}),
    before, operation: { type, ...args }, accepted: result.ok, reason: result.reason, events: mapped(result.events),
    after: snapshot(game, config.width, extra)
  };
}

/** 短的写成一行，长的按层换行：一行格子、一单、一件棋子的改动在 diff 里各占一行。长数列每行 10 个数。 */
function format(value, depth = 0) {
  const flat = JSON.stringify(value);
  if (value === null || typeof value !== 'object' || flat.length <= 150) return flat;
  const pad = ' '.repeat(depth + 1);
  const list = Array.isArray(value);
  const numbers = list && value.every(Number.isInteger);
  const items = numbers ? Array.from({ length: Math.ceil(value.length / 10) }, (_, row) => value.slice(row * 10, (row + 1) * 10).join(','))
    :list ? value.map(item => format(item, depth + 1))
    : Object.entries(value).filter(([, item]) => item !== undefined).map(([key, item]) => `${JSON.stringify(key)}: ${format(item, depth + 1)}`);
  return `${list ? '[' : '{'}\n${pad}${items.join(`,\n${pad}`)}\n${' '.repeat(depth)}${list ? ']' : '}'}`;
}

async function main(args) {
  const options = {};
  for (let i = 0; i < args.length; i += 2) options[args[i]] = args[i + 1];
  const { '--planner': directory, '--scenes': scenesFile, '--out': out } = options;
  if (args.length !== 6 || !directory || !scenesFile || !out) {
    console.error('用法：node GameHeadless/PlannerParity/export.mjs --planner <策划版目录> --scenes <局面模块.mjs> --out <数据.json>');
    process.exit(2);
  }
  const planner = loadPlanner(directory);
  const module = await import(pathToFileURL(resolve(scenesFile)));
  // 局面模块可以改这份配置（只在内存里），改后的内容一并导出。
  // attempt 先试跑一个局面并返回导出的样子，供模块挑出满足条件的随机棋盘。
  const scenes = module.default({
    config: planner.config, plan: planner.plan, stream: projectStream,
    attempt: scene => runScene(planner, scene, { quiet: true })
  });
  if (new Set(scenes.map(scene => scene.name)).size !== scenes.length) fail('局面名重复');
  const { config } = planner;
  const { settings } = config;
  const data = {
    source: planner.source, width: config.width, height: config.height,
    settings: {
      staminaMax: settings.StaminaMax, staminaRecoverSeconds: settings.StaminaRecoverSeconds,
      emitterStaminaCost: settings.EmitterStaminaCost, autoEmitterStaminaCost: settings.AutoEmitterStaminaCost,
      backpackSlots: settings.BackpackInitialSlots
    },
    initial: config.cells.map(cell => ({ unlockDay: cell.day, rewards: rewards(cell.reward) })),
    pieces: exportPieces(config), days: exportDays(config.days), assist: exportAssist(planner.plan.assist, config.days),
    random: (module.random ?? []).map(({ seed, sequence, bound, count }) => {
      const next = projectStream(seed, sequence);
      return { seed, sequence, bound, values: Array.from({ length: count }, () => next(bound)) };
    }),
    scenes: scenes.map(scene => runScene(planner, scene, { extra: module.extra }))
  };
  writeFileSync(out, format(data) + '\n');
  console.error(`已写入 ${out}：${scenes.length} 个局面`);
}

await main(process.argv.slice(2));
