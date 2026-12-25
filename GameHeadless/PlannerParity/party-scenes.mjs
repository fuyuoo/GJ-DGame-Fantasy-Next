// party-planner-parity 的局面：拖动合成触发升级派对。合成后掉落全部清空，两边掉落表不同不影响比对；先掉落后派对见固定用例 party-after-drop。
// 局面由固定种子生成，重跑得到同样的数据。

const time = 1_700_000_000;
/** 派对只升普通产品：低级产品多摆，另混进发射器零件、发射器、资源和道具。 */
const LOW = [101, 102, 301, 302, 303, 501, 502, 601, 602, 701, 901, 902, 1001, 1002];
const OTHERS = [32, 401, 402, 403, 404, 1601, 1602, 1603];

/** 操作前后已触发的等级，按先后。 */
export const extra = S => ({ partyLevels: [...S.partyLevels] });

export default function scenes({ config, plan, stream }) {
  const { width, cells: initial, pieces } = config;
  for (const piece of Object.values(pieces)) piece.drops = [];
  const list = [];
  const rows = board => Array.from({ length: board.length / width }, (_, row) =>
    board.slice(row * width, (row + 1) * width).join(' '));

  /** 随机棋盘上合成一次。step 是合成结果比触发等级高几级，used 是之前触发过的等级。 */
  function merge(name, day, { step = 0, used = [], kind = '普通产品', party = plan.party } = {}) {
    const next = stream(20261225, list.length);
    const pick = items => items[next(items.length)];
    const { orders } = config.days[day - 1];
    const firstNeeds = [pick([1003, 303]), pick([904, 903, 902])];
    const wanted = orders.flatMap(item => item.need).map(([id]) => id);
    const done = [];
    for (const item of orders)
      if (done.length < orders.length - 2 && next(3) === 0 && (!item.afterOrder || done.includes(item.afterOrder))) done.push(item.id);

    const piece = () => pick([() => pick(LOW), () => pick(LOW), () => pick(wanted), () => pick(OTHERS)])();
    const board = initial.map(cell => {
      if (cell.state === 5 && cell.day > day && next(2)) return `${cell.id}D`;
      if (cell.state === 6 && next(3) === 0) return `${cell.id}M`;
      if (cell.state === 7 && next(3) === 0) return `${cell.id}R`;
      return pick(['0E', '0E', `${piece()}H`, `${piece()}B`, `${piece()}N`, `${piece()}N`, `${piece()}N`, `${piece()}N`]);
    });
    const level = party.trigger + step;
    const source = pick(Object.values(pieces).filter(item => item.type === kind && item.next && pieces[item.next].level === level));
    const i = next(board.length);
    const j = (i + 1 + next(board.length - 1)) % board.length;
    board[i] = `${source.id}N`;
    // 目标有时是半遮罩格。
    board[j] = `${source.id}${next(4) ? 'N' : 'H'}`;
    const number = list.length + 1;
    list.push({
      name: `${String(number).padStart(2, '0')}-day${day}-${name}-${source.next}`, seed: 2000 + number, sequence: 20 + number, time,
      // 工程的背包不能放发射器。
      day, done, firstNeeds, board: rows(board), depot: [],
      bag: Array.from({ length: next(5) }, piece).filter(id => pieces[id]?.type !== '发射器'),
      plan: { party }, operation: { type: 'drag', i, j }, prepare: S => { S.partyLevels = [...used]; }
    });
  }

  for (let day = 4; day <= 6; day++) {
    for (let n = 0; n < 4; n++) merge('first', day);
    merge('higher', day, { step: 1, used: [7] });
    merge('lower-after-higher', day, { used: [8] });
    merge('emitter', day, { kind: '发射器', step: day - 4 ? 1 : 0 });
    // 换一组开放日、触发等级和目标等级。
    for (let n = 0; n < 2; n++) merge('trigger5-target4', day, { step: n, party: { unlockDay: 2, trigger: 5, target: 4 } });
    // 不触发：同一等级触发过、差一级。
    merge('repeated', day, { used: [8, 7] });
    merge('below', day, { step: -1 });
  }
  for (const day of [2, 3]) merge('before-unlock', day);
  return list;
}
