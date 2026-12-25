// tool-planner-parity 的局面：道具棋子用在随机棋盘上，每种效果 20 个成功的，另加几个拒绝的。
// 局面由固定种子生成，重跑得到同样的数据；局面名后半段列出它覆盖到的情况。
// 造型机，以及磁力龙卷的结算部分：
// reserved 范围内有留给订单、否则会被卷入的棋子；bag 背包里有留给订单的棋子；lower 有降级产物；
// tie 被扣的棋子有同值的留在原格；fewest 同值也能用更多件凑出；fill 产物多于被扣的格子、放进空格；depot 满盘，产物进临时奖励仓。
// 磁铁的吸合部分（reserved 指留给订单、否则会被吸合的棋子）：
// odd 有同款因为奇数落单；chain 至少三轮；hold 新合出的棋子留给了订单，不再往上合；
// priority 一直留着原先的格子，按列重新挑会换成别的；near 同一轮同款里有到落点一样远的。
// 磁力龙卷另有：pulled 只有吸合有效、没有结算产物；unchanged 只有吸合有效，但结算有产物，照样执行；wind 没有可吸合的，只有结算有效；
// reverse 造型机叠到磁铁上。

const time = 1_700_000_000;
/** 每种效果 20 个成功局面各自必须覆盖的情况，空的不限。 */
const WIND = [
  'reserved', 'reserved', 'reserved', 'bag', 'bag', 'bag', 'lower', 'lower', 'lower', 'tie', 'tie', 'tie',
  'fewest', 'fewest', 'depot', 'depot', 'depot', '', '', ''
];
const REQUIRED = {
  wind: WIND,
  twin: WIND,
  single: [
    'reserved', 'reserved', 'reserved', 'bag', 'bag', 'bag', 'odd', 'odd', 'odd', 'chain', 'chain', 'chain',
    'hold', 'hold', 'hold', 'near', 'near', 'near', '', ''
  ],
  double: [
    'reserved', 'reserved', 'reserved', 'bag', 'bag', 'bag', 'odd', 'odd', 'chain', 'chain', 'chain',
    'hold', 'hold', 'hold', 'priority', 'priority', 'priority', 'near', '', ''
  ],
  storm: [
    'reserved', 'reserved', 'bag', 'bag', 'odd', 'hold', 'priority', 'priority', 'lower', 'lower', 'tie', 'tie',
    'fewest', 'depot', 'depot', 'pulled', 'pulled', 'unchanged', 'wind', 'reverse'
  ]
};
const EFFECTS = Object.keys(REQUIRED);
const REJECTED = 3;
/** 不受道具影响或超过吸入等级的棋子：资源、前置物、发射器、6 级以上产品、三种道具。 */
const OTHERS = [32, 401, 402, 404, 405, 306, 307, 506, 1601, 1602, 1603];
/** 其中磁铁也吸不动的。 */
const FIXED = [32, 401, 402, 404, 405, 1602];
/** 正式六天里没有的组合：一项要几件、多张单抢同一种棋子、低级材料要得多。 */
const CONTESTED = {
  day: 1, rewards: [],
  orders: [
    { id: 91, need: [[303, 2], [502, 1]], rewards: [] },
    { id: 92, need: [[902, 2], [303, 1]], rewards: [] },
    { id: 93, need: [[305, 1], [502, 2]], rewards: [] },
    { id: 94, need: [[301, 3]], rewards: [] }
  ]
};

export default function scenes({ config, plan, stream, attempt }) {
  const { width, height, pieces, cells: initial } = config;
  const value = id => 2 ** (pieces[id].level - 1);
  const isSweepable = id => pieces[id]?.type === '普通产品' && pieces[id].level <= plan.wind.maxLevel;
  const products = Object.values(pieces).filter(piece => isSweepable(piece.id)).map(piece => piece.id);
  const distance = (a, b) => (a % width - b % width) ** 2 + (Math.floor(a / width) - Math.floor(b / width)) ** 2;

  function random(effect, slot, attemptNumber) {
    const next = stream(20261225 + EFFECTS.indexOf(effect), slot * 100000 + attemptNumber);
    const pick = items => items[next(items.length)];
    const contested = next(2) === 0;
    const days = contested ? [CONTESTED] : undefined;
    const day = contested ? 1 : 1 + next(6);
    const { orders } = (days ?? config.days)[day - 1];
    const firstNeeds = [pick([1003, 303]), pick([904, 903, 902])];
    const done = [];
    for (const order of orders)
      if (done.length < orders.length - 1 && next(4) === 0 && (!order.afterOrder || done.includes(order.afterOrder))) done.push(order.id);
    const wanted = orders.filter(order => !done.includes(order.id)).flatMap(order => order.need.map(([id]) => id));
    if (day === 5) wanted.push(...firstNeeds);
    const magnet = !['wind', 'twin'].includes(effect);
    // 磁铁的一部分棋盘几乎都是吸不动的棋子：满盘进仓、全盘没有可配对的，只有这样才碰得到。
    const crowded = magnet && next(3) === 0;

    // 棋盘的疏密、产品种类多少各局不同：满盘测进仓，种类少测同值扣件。
    const emptyShare = pick([0, 0, 2, 5]);
    const kinds = Array.from({ length: pick([3, 6, 20]) }, () => pick(products));
    const piece = () => crowded && next(12) > 0 ? pick(FIXED)
      : next(6) === 0 ? pick(wanted) : next(8) === 0 ? pick(OTHERS) : pick(kinds);
    const board = initial.map(cell => {
      if (cell.state === 5 && cell.day > day && next(3) === 0) return `${cell.id}D`;
      if (cell.state === 6 && next(4) === 0) return `${cell.id}M`;
      if (cell.state === 7 && next(4) === 0) return `${cell.id}R`;
      if (next(10) < emptyShare) return '0E';
      return `${piece()}${pick(['N', 'N', 'N', 'N', 'N', 'N', 'N', 'N', 'H', 'B'])}`;
    });
    const i = next(board.length);
    const other = effect === 'wind' ? null : (i + 1 + next(board.length - 1)) % board.length;
    if (magnet) {
      // 单磁铁的 other 就是目标，保留原来的棋子。
      const reverse = effect === 'storm' && next(2) === 0;
      board[i] = reverse ? '1601N' : '1603N';
      if (effect === 'double' || reverse) board[other] = '1603N';
      else if (effect === 'storm') board[other] = '1601N';
    } else {
      board[i] = '1601N';
      if (other !== null) board[other] = '1601N';
    }
    const bag = Array.from({ length: next(4) }, () => next(2) ? pick(wanted) : pick(products));
    const depot = Array.from({ length: next(3) }, () => pick(products));
    return {
      seed: 2000 + slot, sequence: 10 + slot, time, day, days, done, firstNeeds, bag, depot,
      board: Array.from({ length: height }, (_, row) => board.slice(row * width, (row + 1) * width).join(' ')),
      operation: magnet ? { type: 'magnet', i, j: other }
        : { type: 'wind', i, j: next(board.length), ...(other === null ? {} : { other }) },
      plan: { wind: plan.wind }
    };
  }

  const cellsOf = state => state.board.join(' ').split(' ');
  const idAt = (cells, cell) => parseInt(cells[cell], 10);
  const names = conditions => Object.entries(conditions).filter(([, hit]) => hit).map(([name]) => name);

  /** 造型机结算的扣件和落位覆盖到的情况。 */
  function conversion({ list, back, goods }) {
    const kept = new Set(back.map(item => item.i));
    const spent = list.filter(item => !kept.has(item.i));
    return {
      tie: spent.some(item => back.some(rest => rest.value === item.value)),
      // 价值都是 2 的幂，比它小的合计够大就一定凑得出相同的价值。
      fewest: spent.some(item => back.reduce((sum, rest) => sum + (rest.value < item.value ? rest.value : 0), 0) >= item.value),
      fill: goods.some((item, index) => index >= spent.length && item.i >= 0),
      depot: goods.some(item => item.i < 0)
    };
  }

  /** 造型机的成功局面覆盖到的情况，含义见文件头。 */
  function coveredByWind(effect, { operation, before, events }) {
    const { goods } = events[0];
    const [columns, rows] = effect === 'twin' ? plan.wind.dualRange : plan.wind.range;
    const cells = cellsOf(before);
    const inside = cell => Math.abs(cell % width - operation.j % width) <= columns &&
      Math.abs(Math.floor(cell / width) - Math.floor(operation.j / width)) <= rows;
    const missing = before.reserve.missing.map(([id]) => id);
    const wholePieces = goods.filter(({ id }) => missing.includes(id) && missing.splice(missing.indexOf(id), 1)).length;
    return names({
      reserved: before.reserve.cells.some(cell => inside(cell) && isSweepable(idAt(cells, cell))),
      bag: before.reserve.bag.length > 0,
      lower: wholePieces < goods.length,
      ...conversion(events[0])
    });
  }

  /** 磁铁的成功局面覆盖到的情况，含义见文件头。 */
  function coveredByMagnet(effect, { operation, before, after, events }) {
    const { rounds, conversion: settled } = events[0];
    const cells = cellsOf(before), left = cellsOf(after);
    const first = rounds[0] ?? [], made = rounds.flat();
    const attracted = new Set(first.map(pair => pair.id));
    const touched = new Set(made.flatMap(pair => [pair.src, pair.dst]));
    const kept = new Set(before.reserve.cells);
    const goods = settled?.goods ?? [];
    const back = new Set(settled?.back.map(item => item.i));
    const originals = settled?.list.filter(item => !back.has(item.i)).map(item => item.from) ?? [];
    const changed = goods.some(({ id }) => originals.includes(id) ? !originals.splice(originals.indexOf(id), 1) : true);
    const needs = new Set(before.orders.filter(order => order.state === 'active').flatMap(order => order.need.map(([id]) => id)));
    return names({
      reserved: before.reserve.cells.some(cell => attracted.has(idAt(cells, cell))),
      bag: before.reserve.bag.length > 0,
      odd: cells.some((token, cell) => token.endsWith('N') && attracted.has(parseInt(token, 10)) && !kept.has(cell) && !touched.has(cell)),
      chain: rounds.length >= 3,
      hold: after.reserve.cells.some(cell => made.some(pair => pair.dst === cell && left[cell] === `${pair.to}N`) && pieces[idAt(left, cell)].next),
      priority: before.reserve.cells.some(cell => left[cell] === cells[cell] && !after.reserve.cells.includes(cell)),
      near: rounds.some(pairs => pairs.some(({ id, dst }) => {
        const group = pairs.filter(pair => pair.id === id).flatMap(pair => [pair.src, pair.dst]);
        return group.some(cell => cell !== dst && distance(cell, operation.j) === distance(dst, operation.j));
      })),
      lower: goods.some(({ id }) => !needs.has(id)),
      ...(settled ? conversion(settled) : {}),
      pulled: effect === 'storm' && rounds.length > 0 && goods.length === 0,
      unchanged: goods.length > 0 && !changed,
      wind: rounds.length === 0,
      reverse: effect === 'storm' && idAt(cells, operation.i) === 1601
    });
  }

  const list = [];
  function add(effect, scene, note) {
    const number = String(list.length + 1).padStart(2, '0');
    list.push({ ...scene, name: `${number}-${effect}-day${scene.day}${scene.days ? '-contested' : ''}-${note}` });
  }
  for (const effect of EFFECTS) {
    const covered = effect === 'wind' || effect === 'twin' ? coveredByWind : coveredByMagnet;
    REQUIRED[effect].forEach((required, slot) => {
      for (let n = 0; ; n++) {
        const scene = random(effect, slot, n);
        const result = attempt(scene);
        const hits = result.accepted ? covered(effect, result) : [];
        if (!result.accepted || required && !hits.includes(required)) continue;
        add(effect, scene, hits.join('-') || 'plain');
        break;
      }
    });
    const slots = REQUIRED[effect].length;
    for (let slot = slots, n = 0; slot < slots + REJECTED; n++) {
      const scene = random(effect, slot, n);
      if (attempt(scene).accepted) continue;
      add(effect, scene, 'rejected');
      slot++;
    }
  }
  return list;
}
