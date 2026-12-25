// assist-planner-parity 的局面：领取首盒、第二盒和第三盒起的应援礼盒，以及交付加星。
// 局面由固定种子生成，重跑得到同样的数据。

const time = 1_700_000_000;
/** 每链一两台发射器：同类两台时那条链更容易抽中。804 是自动发射器，609 的袋里有三条链的高级产品。 */
const EMITTERS = [404, 405, 409, 604, 609, 804, 1104, 204];
/** 订单需求以外也会出现的棋子：各链一级和低级产品、资源、发射器零件和道具。 */
const FILLERS = [101, 301, 302, 303, 501, 502, 901, 1001, 32, 402, 1601, 1603];

export default function scenes({ config, plan, stream }) {
  const { width, cells: initial } = config;
  const list = [];
  const rows = board => Array.from({ length: board.length / width }, (_, row) =>
    board.slice(row * width, (row + 1) * width).join(' '));
  const orders = day => config.days[day - 1].orders;

  /**
   * 第 day 天的一个随机局面。empty 是空格数；owned 是在场需求已经持有几成（0–4 对应 0%–100%）；emitters 是可用发射器台数。
   * 盖着的发射器（半遮罩、气泡）总有一两台，不该算进去。
   */
  function add(name, { day, stars, boxes, today = 0, empty, owned = 1, emitters = 2, done, assist, days, operation = { type: 'assist' } }) {
    const number = list.length + 1;
    const next = stream(20261225, number);
    const pick = items => items[next(items.length)];
    const firstNeeds = [pick([1003, 303]), pick([904, 903, 902])];
    const need = (item, i) => item.need.map(([id], k) => day !== 5 || k !== 0 ? id : i === 0 ? firstNeeds[0] : item.bagChoices ? firstNeeds[1] : id);

    const finished = [...done ?? []];
    if (!done)
      for (const item of orders(day).slice(0, -1))
        if (next(3) === 0 && (!item.afterOrder || finished.includes(item.afterOrder))) finished.push(item.id);
    const bag = [];
    const tokens = [];
    for (const id of orders(day).flatMap((item, i) => finished.includes(item.id) ? [] : need(item, i)))
      if (next(4) < owned) next(4) === 0 && bag.length < 5 ? bag.push(id) : tokens.push(`${id}N`);
    for (let n = 0; n < emitters; n++) tokens.push(`${n % 2 ? tokens.at(-1).slice(0, -1) : pick(EMITTERS)}N`);
    tokens.push(`${pick(EMITTERS)}H`, `${pick(EMITTERS)}B`);
    while (tokens.length < width * config.height - empty) tokens.push(`${pick(FILLERS)}${pick(['H', 'B', 'M', 'N'])}`);
    while (tokens.length < width * config.height) tokens.push('0E');
    // 洗牌后按行摆放。
    for (let i = tokens.length - 1; i > 0; i--) {
      const j = next(i + 1);
      [tokens[i], tokens[j]] = [tokens[j], tokens[i]];
    }
    list.push({
      name: `${String(number).padStart(2, '0')}-day${day}-${name}`, seed: 3000 + number * 7, sequence: 20 + number, time, day, days,
      done: finished, firstNeeds, board: rows(tokens), bag, depot: Array.from({ length: next(3) }, () => pick(FILLERS)),
      assist: { stars, boxes, today }, operation, plan: assist ? { assist: { ...plan.assist, ...assist } } : undefined
    });
  }

  // 首盒：三天各四局，缺件多少和空格数不同；没有缺件时用发射器的链。
  for (const day of [3, 4, 5])
    for (const [empty, owned] of [[30, 1], [2, 0], [0, 2], [12, 4]])
      add('first', { day, stars: 2, boxes: 0, empty, owned });
  // 第二盒，道具固定；第 3、4 天道具先发，第 5、6 天道具后发、入仓倒序。
  for (const day of [3, 4, 5, 6])
    for (const [empty, owned] of [[30, 1], [2, 0], [0, 1]])
      add('second', { day, stars: 4, boxes: 1, empty, owned });
  // 第三盒起，道具按权重抽。第 6 天当天可以领好几盒。
  for (const day of [3, 4, 5, 6])
    for (const [boxes, empty, owned] of [[2, 30, 0], [3, 4, 1], [5, 0, 1]])
      add('later', { day, stars: 4, boxes, today: day === 6 ? 2 : 0, empty, owned });
  // 第 3、4 天没有缺件：从发射器取链，两台同类时那条链的权重加倍。
  for (const [day, emitters] of [[3, 1], [3, 4], [4, 2], [4, 6]])
    add('no-missing', { day, stars: 4, boxes: 2, empty: 12, owned: 4, emitters });
  // 换掉件数、等级、道具权重和首盒件数。等级不超过 4：工程的规则配置校验要求每条普通产品链都有抽得到的等级。
  for (const assist of [
    { count: [1, 9], countWeights: [1, 3], levels: [2, 4],levelWeights: [1, 1] },
    { count: [3], countWeights: [1], levels: [1, 4], levelWeights: [0, 1], toolWeights: { dryer: 0, butterfly: 1, magnet: 5 } },
    { levels: [3],levelWeights: [1], firstTools: ['magnet', 'dryer', 'magnet'] }
  ])
    add('config', { day: 6, stars: 4, boxes: 2, empty: 20, assist: { ...assist } });
  add('config-first', { day: 4, stars: 3, boxes: 0, empty: 20, assist: { firstTarget: 3, firstCount: 8, firstTools: ['magnet'] } });
  // 拒绝。
  add('locked', { day: 2, stars: 0, boxes: 0, empty: 20 });
  add('limited', { day: 5, stars: 4, boxes: 3, today: 1, empty: 20 });
  add('limited-and-short', { day: 5, stars: 1, boxes: 3, today: 1, empty: 20 });
  add('first-short', { day: 3, stars: 1, boxes: 0, empty: 20 });
  add('later-short', { day: 6, stars: 3, boxes: 4, empty: 20 });
  add('first-nothing', { day: 3, stars: 2, boxes: 0, empty: 20, owned: 4, emitters: 0 });
  add('nothing-missing', { day: 6, stars: 4, boxes: 2, empty: 20, owned: 4 });
  add('no-emitter', { day: 4, stars: 4, boxes: 2, empty: 20, owned: 4, emitters: 0 });
  // 交付加星：解锁前不加，没满加一颗，满了不加；目标随盒数变。
  for (const [day, stars, boxes] of [[2, 0, 0], [3, 0, 0], [3, 2, 0], [4, 2, 1], [5, 3, 2], [6, 4, 1]])
    add('deliver', { day, stars, boxes, empty: 20, owned: 4, done: [], operation: { type: 'order', id: orders(day)[0].id } });
  return list;
}
