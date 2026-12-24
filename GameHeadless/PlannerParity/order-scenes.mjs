// order-planner-parity 的局面：在场订单、可变需求、订单金币、交付结果和随机流。
// 局面由固定种子生成，重跑得到同样的数据。

export const random = [
  { seed: 12345, sequence: 1, bound: 2147483647, count: 120 },
  { seed: 7, sequence: 4294967297, bound: 10000, count: 120 },
  { seed: -20261224, sequence: 88, bound: 13, count: 120 }
];

const time = 1_700_000_000;
/** 订单需求以外也会出现的棋子：低级产品、别的链、资源、发射器零件和三种道具。 */
const FILLERS = [101, 301, 302, 303, 501, 502, 601, 902, 32, 402, 1601, 1602, 1603];

/** 正式六天里没有的组合：一项要几件、几张单抢同一种棋子、追加单接着追加单、订单带额外奖励。 */
const CONTESTED = {
  day: 1, rewards: [['钻石', 0, 10]],
  orders: [
    { id: 91, need: [[303, 2]], rewards: [] },
    { id: 92, need: [[303, 1], [502, 3]], rewards: [['钻石', 0, 2]] },
    { id: 93, need: [[502, 1], [303, 1]], rewards: [], afterOrder: 91 },
    { id: 94, need: [[902, 2], [303, 1]], rewards: [['棋子', 301, 2]] },
    { id: 95, need: [[902, 1]], rewards: [], afterOrder: 93 }
  ]
};

export default function scenes({ config, plan, stream }) {
  const { width, cells: initial } = config;
  const list = [];
  const rows = board => Array.from({ length: board.length / width }, (_, row) =>
    board.slice(row * width, (row + 1) * width).join(' '));
  function add(scene) {
    const number = list.length + 1;
    list.push({ seed: 1000 + number, sequence: 10 + number, time, ...scene, name: `${String(number).padStart(2, '0')}-${scene.name}` });
  }

  /** 随机棋盘上交付一单。给出 finished 和 order 时按它们来并补齐棋子，否则完成情况、目标单和棋子够不够都随机。 */
  function deliver(day, { days, finished, order, limit = plan.orderLimit, price = plan.orderGoldPerLevelOne } = {}) {
    const next = stream(20261224, list.length);
    const pick = items => items[next(items.length)];
    const { orders } = (days ?? config.days)[day - 1];
    const firstNeeds = [pick([1003, 303]), pick([904, 903, 902])];
    const need = item => item.need.map(([id, count], i) => [
      day !== 5 || i !== 0 ? id : item === orders[0] ? firstNeeds[0] : item.bagChoices ? firstNeeds[1] : id, count]);

    // 按配置顺序随机完成几单，至少留一单；前置单没完成的追加单不能先完成。
    const done = finished ?? [];
    const most = finished ? 0 : next(orders.length);
    for (const item of orders)
      if (done.length < most && next(2) && (!item.afterOrder || done.includes(item.afterOrder))) done.push(item.id);
    const left = orders.filter(item => !done.includes(item.id));
    const target = orders.find(item => item.id === order) ?? left[list.length % left.length];

    const wanted = left.flatMap(need).map(([id]) => id);
    const piece = () => next(2) ? pick(wanted) : pick(FILLERS);
    const board = initial.map(cell => {
      if (cell.state === 5 && cell.day > day && next(2)) return `${cell.id}D`;
      if (cell.state === 6 && next(3) === 0) return `${cell.id}M`;
      if (cell.state === 7 && next(3) === 0) return `${cell.id}R`;
      return pick(['0E', '0E', '0E', '0E', `${piece()}H`, `${piece()}B`, `${piece()}N`, `${piece()}N`, `${piece()}N`]);
    });
    const bag = Array.from({ length: next(6) }, piece);
    // 随机的局面里三局补齐两局，得到交付成功和棋子不够两种结果。
    if (order || list.length % 3) {
      for (const [id, count] of need(target)) {
        const owned = board.filter(cell => cell === `${id}N`).length + bag.filter(item => item === id).length;
        for (let n = owned; n < count; n++) {
          if (next(3) === 0) bag.push(id);
          else board[pick(board.flatMap((cell, i) => cell === '0E' ? [i] : []))] = `${id}N`;
        }
      }
    }
    add({
      name: `day${day}${days ? '-contested' : ''}-deliver-${target.id}`, day, days, done, firstNeeds, board: rows(board), bag,
      depot: Array.from({ length: next(3) }, () => pick(FILLERS)), operation: { type: 'order', id: target.id },
      plan: { orderLimit: limit, orderGoldPerLevelOne: price }
    });
  }

  for (let day = 1; day <= 6; day++)
    for (let n = 0; n < 3; n++) deliver(day);
  // 交付两张可变需求单。
  for (const [order, finished] of [[30051, []], [30054, [30051]], [30054, []]]) deliver(5, { order, finished });
  // 在场上限和金币单价换成别的值。
  for (const [day, limit, price] of [[3, 2, 3], [4, 1, 10], [5, 3, 2], [6, 7, 1], [6, 2, 0]]) deliver(day, { limit, price });
  // 前四局交付成功；第五局的 95 等着 93，棋子齐也拒绝；第六局的 94 排在上限之外，同样拒绝。
  for (const [order, finished, limit] of [[91, [], 5], [92, [91], 2], [93, [91, 92], 1], [94, [91], 3], [95, [91, 92], 5], [94, [], 2]])
    deliver(1, { days: [CONTESTED], order, finished, limit });

  // 领取第 4 天的奖励进入第 5 天，两张可变需求单在这时定下。气泡、半遮罩、遮罩和临时奖励仓里的都不算持有。
  const finished = config.days[3].orders.map(order => order.id);
  for (const [name, held, bag, depot] of [
    ['first-choices-on-board', ['1003N', '903N', '904N', '902N'], [], []],
    ['last-choices-on-board', ['303N', '902N'], [], []],
    ['middle-choice', ['904B', '903N', '902N', '1003H'], [], []],
    ['first-choices-in-bag', ['902N', '303N'], [904, 1003], []],
    ['nothing-counts', ['301N', '1003B', '904H', '903M'], [], [1003, 904, 903]],
    ['nothing-held', ['301N'], [], []]
  ]) {
    const board = initial.map(cell => cell.state === 5 && cell.day > 4 ? `${cell.id}D` : '0E');
    // 从右下角往前依次放进空格。
    for (const cell of held) board[board.lastIndexOf('0E')] = cell;
    add({
      name: `day4-claim-${name}`, day: 4, done: finished, board: rows(board), bag, depot, operation: { type: 'claim' },
      prepare: S => { S.photos[4] = { image: 'x' }; }
    });
  }

  // 点发射器，产物由策划版规则自己抽随机：证明换掉的随机流真的在规则里生效。
  for (const [day, emitter] of [[1, 404], [3, 405], [4, 406], [4, 405], [6, 804]]) {
    const board = initial.map((_, i) => i === 24 ? `${emitter}N` : i === 23 ? '301N' : '0E');
    add({ name: `day${day}-emit-${emitter}`, day, board: rows(board), operation: { type: 'emit', i: 24 } });
  }
  return list;
}
