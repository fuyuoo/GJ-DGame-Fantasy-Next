// tool-planner-parity 的局面：道具棋子用在随机棋盘上，每种效果 20 个成功的，另加几个拒绝的。
// 局面由固定种子生成，重跑得到同样的数据；局面名后半段列出它覆盖到的情况：
// reserved 范围内有留给订单、否则会被卷入的棋子；bag 背包里有留给订单的棋子；lower 有降级产物；
// tie 被扣的棋子有同值的留在原格；fewest 同值也能用更多件凑出；fill 产物多于被扣的格子、放进空格；depot 满盘，产物进临时奖励仓。

const time = 1_700_000_000;
const EFFECTS = ['wind', 'twin'];
/** 每种效果 20 个成功局面各自必须覆盖的情况，空的不限。 */
const REQUIRED = [
  'reserved', 'reserved', 'reserved', 'bag', 'bag', 'bag', 'lower', 'lower', 'lower', 'tie', 'tie', 'tie',
  'fewest', 'fewest', 'depot', 'depot', 'depot', '', '', ''
];
const REJECTED = 3;
/** 不受道具影响或超过吸入等级的棋子：资源、前置物、发射器、6 级以上产品、三种道具。 */
const OTHERS = [32, 401, 402, 404, 405, 306, 307, 506, 1601, 1602, 1603];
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

    // 棋盘的疏密、产品种类多少各局不同：满盘测进仓，种类少测同值扣件。
    const emptyShare = pick([0, 0, 2, 5]);
    const kinds = Array.from({ length: pick([3, 6, 20]) }, () => pick(products));
    const piece = () => next(6) === 0 ? pick(wanted) : next(8) === 0 ? pick(OTHERS) : pick(kinds);
    const board = initial.map(cell => {
      if (cell.state === 5 && cell.day > day && next(3) === 0) return `${cell.id}D`;
      if (cell.state === 6 && next(4) === 0) return `${cell.id}M`;
      if (cell.state === 7 && next(4) === 0) return `${cell.id}R`;
      if (next(10) < emptyShare) return '0E';
      return `${piece()}${pick(['N', 'N', 'N', 'N', 'N', 'N', 'N', 'N', 'H', 'B'])}`;
    });
    const i = next(board.length);
    const other = effect === 'twin' ? (i + 1 + next(board.length - 1)) % board.length : null;
    board[i] = '1601N';
    if (other !== null) board[other] = '1601N';
    const bag = Array.from({ length: next(4) }, () => next(2) ? pick(wanted) : pick(products));
    const depot = Array.from({ length: next(3) }, () => pick(products));
    return {
      seed: 2000 + slot, sequence: 10 + slot, time, day, days, done, firstNeeds, bag, depot,
      board: Array.from({ length: height }, (_, row) => board.slice(row * width, (row + 1) * width).join(' ')),
      operation: { type: 'wind', i, j: next(board.length), ...(other === null ? {} : { other }) }, plan: { wind: plan.wind }
    };
  }

  /** 成功局面覆盖到的情况，含义见文件头。 */
  function covered(effect, { operation, before, events }) {
    const { list, back, goods } = events[0];
    const [columns, rows] = effect === 'twin' ? plan.wind.dualRange : plan.wind.range;
    const cells = before.board.join(' ').split(' ');
    const inside = cell => Math.abs(cell % width - operation.j % width) <= columns &&
      Math.abs(Math.floor(cell / width) - Math.floor(operation.j / width)) <= rows;
    const kept = new Set(back.map(item => item.i));
    const spent = list.filter(item => !kept.has(item.i));
    const missing = before.reserve.missing.map(([id]) => id);
    const wholePieces = goods.filter(({ id }) => missing.includes(id) && missing.splice(missing.indexOf(id), 1)).length;
    return Object.entries({
      reserved: before.reserve.cells.some(cell => inside(cell) && isSweepable(parseInt(cells[cell], 10))),
      bag: before.reserve.bag.length > 0,
      lower: wholePieces < goods.length,
      tie: spent.some(item => back.some(rest => rest.value === item.value)),
      // 价值都是 2 的幂，比它小的合计够大就一定凑得出相同的价值。
      fewest: spent.some(item => back.reduce((sum, rest) => sum + (rest.value < item.value ? rest.value : 0), 0) >= item.value),
      fill: goods.some((item, index) => index >= spent.length && item.i >= 0),
      depot: goods.some(item => item.i < 0)
    }).filter(([, hit]) => hit).map(([name]) => name);
  }

  const list = [];
  function add(effect, scene, note) {
    const number = String(list.length + 1).padStart(2, '0');
    list.push({ ...scene, name: `${number}-${effect}-day${scene.day}${scene.days ? '-contested' : ''}-${note}` });
  }
  for (const effect of EFFECTS) {
    REQUIRED.forEach((required, slot) => {
      for (let n = 0; ; n++) {
        const scene = random(effect, slot, n);
        const result = attempt(scene);
        const hits = result.accepted ? covered(effect, result) : [];
        if (!result.accepted || required && !hits.includes(required)) continue;
        add(effect, scene, hits.join('-') || 'plain');
        break;
      }
    });
    for (let slot = REQUIRED.length, n = 0; slot < REQUIRED.length + REJECTED; n++) {
      const scene = random(effect, slot, n);
      if (attempt(scene).accepted) continue;
      add(effect, scene, 'rejected');
      slot++;
    }
  }
  return list;
}
