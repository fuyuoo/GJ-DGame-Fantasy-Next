// tool-butterfly-parity 的局面：蝴蝶发夹用在随机棋盘上，每种用法 20 个成功的，另加几个拒绝的。
// 用法：auto 单蝶自动选，piece 单蝶指定材料，order 单蝶指定订单，double 双蝶，wind 蝶加造型机，magnet 蝶加磁铁。
// 新用法加在最后：已有局面的编号和随机数不变。
// 局面由固定种子生成，重跑得到同样的数据；局面名后半段列出它覆盖到的情况：
// skip 最高的缺件订单没补上，换了后面的；shared 补的棋子有同款在场，但留给了别的订单；gap 跨了不止一级；
// rival 同款材料不止一件，要挑落点或次序；locked 同款材料有半遮罩或气泡里的；bag 背包里有留给订单的棋子；
// high 目标是 6 级以上；directed 不指定时会选别的材料或订单；
// several 双蝶补了不止一件；full 双蝶补满三件；pair 一张订单一次补了不止一件；
// spread 双蝶第二件起没有选离参考格最近的那件。
// 两种组合：skip、bag、high 同上；reverse 发夹是被叠的那一件；reserved 有留给订单、否则会被用掉的棋子。
// 蝶加造型机另有：orders 一块补了不止一张单；back 有没被扣、留在原格的；fill 产物多于被扣的格子、放进空格；depot 满盘，产物进临时奖励仓；
// lower 按造型机的规则还会给降级材料，这里没有给；near 换到离目标格更近的中心，选的区域会不同。
// 蝶加磁铁另有：exact 正好四件同款；more 不止四件；near 选中的四件里有到目标格一样远的；edge 第四件和没选上的一样远；locked 同款有半遮罩或气泡里的。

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
  ],
  wind: [
    'orders', 'orders', 'orders', 'skip', 'skip', 'skip', 'back', 'back', 'fill', 'fill', 'depot', 'depot', 'lower', 'lower',
    'reserved', 'reserved', 'bag', 'reverse', 'near', 'near'
  ],
  magnet: [
    'exact', 'exact', 'exact', 'more', 'more', 'more', 'near', 'near', 'edge', 'edge', 'edge', 'skip', 'skip', 'skip',
    'reserved', 'reserved', 'bag', 'locked', 'reverse', 'high'
  ]
};
const USES = Object.keys(REQUIRED);
const REJECTED = 3;
/** 蝴蝶用不了的棋子：资源、前置物、发射器、三种道具。 */
const OTHERS = [32, 401, 402, 404, 405, 1601, 1602, 1603];
const BUTTERFLY = 1602;
/** 两种组合里和发夹叠放的道具。 */
const PARTNERS = { wind: 1601, magnet: 1603 };
/** 蝶加造型机用的订单：要的多是低级棋子，一块才补得上几张单，产物才会比被扣的多。 */
const CHEAP = {
  day: 1, rewards: [],
  orders: [
    { id: 81, need: [[303, 1], [502, 1]], rewards: [] },
    { id: 82, need: [[902, 2], [301, 1]], rewards: [] },
    { id: 83, need: [[501, 1], [302, 1]], rewards: [] },
    { id: 84, need: [[305, 1], [901, 1]], rewards: [] },
    { id: 85, need: [[503, 1]], rewards: [] }
  ]
};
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
    const days = contested ? [use === 'wind' ? CHEAP : CONTESTED] : undefined;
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
    // 蝶加磁铁只认低三级的同款。
    const kinds = wanted.flatMap(id => (use === 'magnet' ? [3] : [1, 2, 3, 4]).map(gap => lower(id, gap))).filter(id => id);
    if (!kinds.length) return null;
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
    if (PARTNERS[use]) {
      const reverse = next(2) === 0;
      board[reverse ? i : other] = `${PARTNERS[use]}N`;
      board[reverse ? other : i] = `${BUTTERFLY}N`;
    }
    // 指定材料时目标不能是道具，那是组合。
    if (use === 'piece' && [1601, 1602, 1603].includes(parseInt(board[other], 10))) board[other] = `${pick(kinds)}N`;
    const bag = Array.from({ length: next(4) }, () => next(2) ? pick(wanted) : pick(products));
    const depot = Array.from({ length: next(3) }, () => pick(products));
    return {
      seed: 3000 + slot, sequence: 10 + slot, time, day, days, done, firstNeeds, bag, depot,
      board: Array.from({ length: height }, (_, row) => board.slice(row * width, (row + 1) * width).join(' ')),
      operation: { type: 'butterfly', i, j: ['piece', 'double', 'wind', 'magnet'].includes(use) ? other : i, ...(use === 'order' ? { order: pick(open).id } : {}) },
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

  /** 两种组合的成功局面覆盖到的情况，含义见文件头。 */
  function coveredByCombo(scene, { operation, before, events }) {
    const { variant, results, wind, source, steps: [low] = [] } = events[0];
    const cells = before.board.join(' ').split(' ');
    const kept = new Set(before.reserve.cells);
    const levelOf = order => Math.max(...before.orders.find(item => item.id === order).need.map(([id]) => pieces[id].level));
    const orders = new Set(results.map(item => item.order));
    const conditions = {
      reverse: parseInt(cells[operation.i], 10) !== BUTTERFLY,
      skip: before.reserve.missing.some(([, order]) => levelOf(order) > Math.max(...[...orders].map(levelOf))),
      bag: before.reserve.bag.length > 0,
      high: results.some(item => pieces[item.id].level >= 6)
    };
    if (variant === 'wind') {
      const { center, list, back } = wind;
      const spent = list.length - back.length;
      const total = list.reduce((sum, item) => sum + item.value, 0);
      const inside = cell => Math.abs(cell % width - center % width) <= 1 && Math.abs(Math.floor(cell / width) - Math.floor(center / width)) <= 1;
      // 把道具换到中心格旁边的另一头再用一次，只有距离在变。
      const moved = board => {
        const swapped = board.join(' ').split(' ');
        [swapped[operation.i], swapped[operation.j]] = [swapped[operation.j], swapped[operation.i]];
        return Array.from({ length: height }, (_, row) => swapped.slice(row * width, (row + 1) * width).join(' '));
      };
      const other = attempt({ ...scene, board: moved(scene.board), operation: { ...operation, i: operation.j, j: operation.i } });
      Object.assign(conditions, {
        orders: orders.size > 1,
        back: back.length > 0,
        fill: results.some((item, index) => index >= spent && item.i >= 0),
        depot: results.some(item => item.i < 0),
        lower: orders.size < new Set(before.reserve.missing.map(([, order]) => order)).size &&
          Math.ceil(total * plan.wind.numerator / plan.wind.denominator) > wind.cost,
        reserved: before.reserve.cells.some(cell => inside(cell) && pieces[parseInt(cells[cell], 10)]?.level <= plan.wind.maxLevel),
        near: other.accepted && other.events[0].wind.center !== center
      });
    } else {
      const distance = cell => steps(cell, operation.j);
      const pool = cells.flatMap((token, cell) => token === `${low}N` && !kept.has(cell) ? [cell] : []);
      Object.assign(conditions, {
        exact: pool.length === 4,
        more: pool.length > 4,
        near: new Set(source.map(distance)).size < 4,
        edge: pool.some(cell => !source.includes(cell) && distance(cell) === distance(source[3])),
        reserved: before.reserve.cells.some(cell => cells[cell] === `${low}N`),
        locked: cells.includes(`${low}H`) || cells.includes(`${low}B`)
      });
    }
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
        if (!scene) continue;
        const result = attempt(scene);
        const hits = result.accepted ? (PARTNERS[use] ? coveredByCombo : covered)(scene, result) : [];
        if (!result.accepted || required && !hits.includes(required)) continue;
        add(use, scene, hits.join('-') || 'plain');
        break;
      }
    });
    const slots = REQUIRED[use].length;
    for (let slot = slots, n = 0; slot < slots + REJECTED; n++) {
      const scene = random(use, slot, n);
      if (!scene || attempt(scene).accepted) continue;
      add(use, scene, 'rejected');
      slot++;
    }
  }
  return list;
}
