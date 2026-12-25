// tool-butterfly-parity 的局面：蝴蝶发夹用在随机棋盘上，每种用法 20 个成功的，另加几个拒绝的。
// 用法：auto 单蝶自动选，piece 单蝶指定材料，order 单蝶指定订单，double 双蝶。
// 局面由固定种子生成，重跑得到同样的数据；局面名后半段列出它覆盖到的情况：
// skip 最高的缺件订单没补上，换了后面的；shared 补的棋子有同款在场，但留给了别的订单；gap 跨了不止一级；
// rival 同款材料不止一件，要挑落点或次序；locked 同款材料有半遮罩或气泡里的；bag 背包里有留给订单的棋子；
// high 目标是 6 级以上；directed 不指定时会选别的材料或订单；
// several 双蝶补了不止一件；full 双蝶补满三件；pair 一张订单一次补了不止一件；
// spread 双蝶第二件起没有选离参考格最近的那件。

const time = 1_700_000_000;
/** 每种用法 20 个成功局面各自必须覆盖的情况，空的不限。 */
const REQUIRED = {
  auto: [
    'skip', 'skip', 'skip', 'shared', 'shared', 'shared', 'gap', 'gap', 'gap', 'rival', 'rival', 'locked', 'locked',
    'bag', 'bag', 'high', 'high', 'high', '', ''
  ],
  piece: [
    'directed', 'directed', 'directed', 'directed', 'directed', 'skip', 'skip', 'shared', 'shared', 'gap', 'gap', 'rival', 'rival',
    'bag', 'bag', 'high', 'high', '', '', ''
  ],
  order: [
    'directed', 'directed', 'directed', 'directed', 'directed', 'shared', 'shared', 'gap', 'gap', 'rival', 'rival',
    'locked', 'locked', 'bag', 'bag', 'high', 'high', '', '', ''
  ],
  double: [
    'several', 'several', 'full', 'full', 'full', 'pair', 'pair', 'pair', 'spread', 'spread', 'spread', 'skip', 'skip', 'skip',
    'shared', 'shared', 'gap', 'gap', 'bag', 'high'
  ]
};
const USES = Object.keys(REQUIRED);
const REJECTED = 3;
/** 蝴蝶用不了的棋子：资源、前置物、发射器、三种道具。 */
const OTHERS = [32, 401, 402, 404, 405, 1601, 1602, 1603];
const BUTTERFLY = 1602;
/** 正式六天里没有的组合：一项要几件、一单要几种、多张单抢同一种棋子、等级从 2 到 9。 */
const CONTESTED = {
  day: 1, rewards: [],
  orders: [
    { id: 91, need: [[303, 1], [502, 1]], rewards: [] },
    { id: 92, need: [[305, 1]], rewards: [] },
    { id: 93, need: [[305, 1], [903, 2]], rewards: [] },
    { id: 94, need: [[508, 1], [305, 1]], rewards: [] },
    { id: 95, need: [[707, 1]], rewards: [] },
    { id: 96, need: [[309, 1], [502, 1]], rewards: [] },
    { id: 97, need: [[506, 1]], rewards: [] }
  ]
};

export default function scenes({ config, plan, stream, attempt }) {
  const { width, height, pieces, cells: initial } = config;
  const products = Object.values(pieces).filter(piece => piece.type === '普通产品').map(piece => piece.id);
  const steps = (a, b) => Math.abs(a % width - b % width) + Math.abs(Math.floor(a / width) - Math.floor(b / width));
  const lower = (id, gap) => products.find(other => pieces[other].chain === pieces[id].chain && pieces[other].level === pieces[id].level - gap);

  function random(use, slot, attemptNumber) {
    const next = stream(20261226 + USES.indexOf(use), slot * 100000 + attemptNumber);
    const pick = items => items[next(items.length)];
    const contested = next(2) === 0;
    const days = contested ? [CONTESTED] : undefined;
    const day = contested ? 1 : 1 + next(6);
    const { orders } = (days ?? config.days)[day - 1];
    const firstNeeds = [pick([1003, 303]), pick([904, 903, 902])];
    const done = [];
    for (const order of orders)
      if (done.length < orders.length - 1 && next(4) === 0 && (!order.afterOrder || done.includes(order.afterOrder))) done.push(order.id);
    const open = orders.filter(order => !done.includes(order.id));
    const wanted = open.flatMap(order => order.need.map(([id]) => id));
    if (day === 5) wanted.push(...firstNeeds);

    // 棋盘的疏密、材料的多少各局不同：材料少才会整单放弃、换单，材料多才要挑落点。
    const emptyShare = pick([0, 2, 5]);
    const materialShare = pick([1, 3, 6]);
    const kinds = wanted.flatMap(id => [1, 2, 3, 4].map(gap => lower(id, gap))).filter(id => id);
    const few = Array.from({ length: pick([2, 4, 30]) }, () => pick(kinds));
    const piece = () => next(12) === 0 ? pick(wanted) : next(10) < materialShare ? pick(few) : next(4) === 0 ? pick(OTHERS) : pick(products);
    const board = initial.map(cell => {
      if (cell.state === 5 && cell.day > day && next(3) === 0) return `${cell.id}D`;
      if (cell.state === 6 && next(4) === 0) return `${cell.id}M`;
      if (cell.state === 7 && next(4) === 0) return `${cell.id}R`;
      if (next(10) < emptyShare) return '0E';
      return `${piece()}${pick(['N', 'N', 'N', 'N', 'N', 'N', 'N', 'N', 'H', 'B'])}`;
    });
    const i = next(board.length);
    const other = (i + 1 + next(board.length - 1)) % board.length;
    board[i] = `${BUTTERFLY}N`;
    if (use === 'double') board[other] = `${BUTTERFLY}N`;
    // 指定材料时目标不能是道具，那是组合。
    if (use === 'piece' && [1601, 1602, 1603].includes(parseInt(board[other], 10))) board[other] = `${pick(kinds)}N`;
    const bag = Array.from({ length: next(4) }, () => next(2) ? pick(wanted) : pick(products));
    const depot = Array.from({ length: next(3) }, () => pick(products));
    return {
      seed: 3000 + slot, sequence: 10 + slot, time, day, days, done, firstNeeds, bag, depot,
      board: Array.from({ length: height }, (_, row) => board.slice(row * width, (row + 1) * width).join(' ')),
      operation: { type: 'butterfly', i, j: use === 'piece' || use === 'double' ? other : i, ...(use === 'order' ? { order: pick(open).id } : {}) },
      plan: { wind: plan.wind, butterfly: plan.butterfly }
    };
  }

  /** 成功局面覆盖到的情况，含义见文件头。 */
  function covered(scene, { operation, before, events }) {
    const { variant, results } = events[0];
    const cells = before.board.join(' ').split(' ');
    const kept = new Set(before.reserve.cells);
    const at = (cell, state) => cells[cell] === `${state}`;
    const same = id => cells.flatMap((_, cell) => at(cell, `${id}N`) && !kept.has(cell) ? [cell] : []);
    const missing = Map.groupBy(before.reserve.missing, ([, order]) => order);
    const levelOf = order => Math.max(...before.orders.find(item => item.id === order).need.map(([id]) => pieces[id].level));
    const top = Math.max(...[...missing.keys()].map(levelOf));
    const anchors = [3 * width + 1, 7 * width + 3, 3 * width + 5];
    const free = operation.j === operation.i && operation.order === undefined ? null
      : attempt({ ...scene, operation: { type: 'butterfly', i: operation.i, j: operation.i } }).events[0]?.results;
    const conditions = {
      skip: !results.some(item => levelOf(item.order) === top),
      shared: results.some(item => before.reserve.cells.some(cell => at(cell, `${item.id}N`))),
      gap: results.some(item => pieces[item.id].level - pieces[item.from].level > 1),
      rival: results.some(item => same(item.from).length > 1),
      locked: results.some(item => cells.includes(`${item.from}H`) || cells.includes(`${item.from}B`)),
      bag: before.reserve.bag.length > 0,
      high: results.some(item => pieces[item.id].level >= 6),
      directed: variant === 'single' && free !== null && (free?.[0].i !== results[0].i || free[0].order !== results[0].order),
      several: results.length > 1,
      full: results.length === 3,
      pair: new Set(results.map(item => item.order)).size < results.length,
      spread: variant === 'double' && results.some((item, n) => n > 0 && same(item.from).some(cell =>
        !results.slice(0, n).some(used => used.i === cell) && steps(cell, anchors[n]) < steps(item.i, anchors[n])))
    };
    return Object.entries(conditions).filter(([, hit]) => hit).map(([name]) => name);
  }

  const list = [];
  function add(use, scene, note) {
    const number = String(list.length + 1).padStart(2, '0');
    list.push({ ...scene, name: `${number}-${use}-day${scene.day}${scene.days ? '-contested' : ''}-${note}` });
  }
  for (const use of USES) {
    REQUIRED[use].forEach((required, slot) => {
      for (let n = 0; ; n++) {
        const scene = random(use, slot, n);
        const result = attempt(scene);
        const hits = result.accepted ? covered(scene, result) : [];
        if (!result.accepted || required && !hits.includes(required)) continue;
        add(use, scene, hits.join('-') || 'plain');
        break;
      }
    });
    const slots = REQUIRED[use].length;
    for (let slot = slots, n = 0; slot < slots + REJECTED; n++) {
      const scene = random(use, slot, n);
      if (attempt(scene).accepted) continue;
      add(use, scene, 'rejected');
      slot++;
    }
  }
  return list;
}
