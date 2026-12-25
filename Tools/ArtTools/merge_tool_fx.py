"""生成道具表现的特效图集 MergeToolFx.png（512×512）：上面三行是 4×4 一格的小图，底部一行是横向渐变。

用法（仓库根目录，需要 numpy、Pillow）：
    python -X utf8 Tools/ArtTools/merge_tool_fx.py --planner <HTML策划先行版目录> --out .agents/runs/<run-id>/MergeToolFx.png

--planner 只读，从 assets/media.json 取策划版的闪光图 spark。输出先放 .agents/runs/，看过再用 Unity 资源导入命令覆盖
GameUnity/Assets/AssetArt/Effects/Textures/MergeToolFx.png（保留原 .meta）。

每格的用途与读它的代码要一起改：
- 小图下标：MergeToolPaint.cs 的 MergeToolSprite，粒子系统（MergeToolShow.prefab）的贴图页，着色器 MergeToolCyclone.shader 的 Cell；
- 渐变行号：MergeToolCyclone.shader 的 Ramp 与 MergeToolCycloneMesh.cs 的 *_SILK。
图集已经放满（12～15 格的位置是渐变），别的道具要新图时另建一张图集：import 本文件，复用 cell、glow、polygon、ring、box 和 planner_image。
"""
import argparse
import base64
import io
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

SCALE = 4  # 每格先放大画再缩小，得到平滑边缘
CELL = 128
SIZE = CELL * SCALE

_y, _x = np.mgrid[0:SIZE, 0:SIZE]
X = (_x + .5) / SIZE * 2 - 1
Y = (_y + .5) / SIZE * 2 - 1
R = np.hypot(X, Y)


def cell(alpha, rgb=None):
    """缩成一格；颜色按不透明度加权，边缘不发黑。"""
    alpha = np.clip(alpha, 0, 1)
    rgb = np.ones((SIZE, SIZE, 3)) if rgb is None else rgb
    small = np.dstack([rgb * alpha[..., None], alpha]).reshape(CELL, SCALE, CELL, SCALE, 4).mean((1, 3))
    a = small[..., 3:]
    return np.dstack([np.where(a > 0, small[..., :3] / np.maximum(a, 1e-6), 1), a])


def glow(*stops):
    """从中心到边缘的柔光，stops 是（半径，不透明度）。"""
    return cell(np.interp(R, *zip(*stops)))


def polygon(points):
    image = Image.new('L', (SIZE, SIZE))
    ImageDraw.Draw(image).polygon([((x + 1) / 2 * SIZE, (y + 1) / 2 * SIZE) for x, y in points], fill=255)
    return cell(np.asarray(image) / 255)


def four_point_star():
    points = []
    for i in range(4):
        turn = i * np.pi / 2
        end, start = (1.28, 1) if i % 2 else (1, 1.28)
        for t in np.linspace(0, 1, 24, endpoint=False):
            x = 2 * t * (1 - t) * .09 + t * t * end
            y = (1 - t) ** 2 * -start + 2 * t * (1 - t) * -.07
            points.append(((x * np.cos(turn) - y * np.sin(turn)) / 1.3, (x * np.sin(turn) + y * np.cos(turn)) / 1.3))
    return polygon(points)


def five_point_star():
    radius = [(.5 if i % 2 else 1) * .86 for i in range(10)]
    return polygon([(np.cos(i * np.pi / 5 - np.pi / 2) * r, np.sin(i * np.pi / 5 - np.pi / 2) * r) for i, r in enumerate(radius)])


def twinkle(spark):
    """策划版 twinkle：半径 28 的暖色柔光上叠 114 像素的闪光图。"""
    star = np.asarray(spark.convert('RGBA').resize((SIZE, SIZE), Image.LANCZOS)) / 255.
    radius = R * 57 / 28
    light = np.interp(radius, [0, .28, 1], [1, .478, 0]) * (radius < 1) * .8
    warm = np.array([255, 241, 174]) / 255
    top = star[..., 3]
    alpha = top + light * (1 - top)
    rgb = (star[..., :3] * top[..., None] + warm * (light * (1 - top))[..., None]) / np.maximum(alpha, 1e-6)[..., None]
    return cell(alpha, rgb)


def ring(width):
    return cell(np.clip((width / 2 - abs(R - .88)) / .02 + .5, 0, 1))


def box(width, height):
    return cell(np.clip((width - abs(X)) / .03, 0, 1) * np.clip((height - abs(Y)) / .03, 0, 1))


def sprites(spark):
    return [
        glow((0, 1), (.32, .667), (1, 0)),  # 0 较实的柔光
        glow((0, 1), (.28, .478), (1, 0)),  # 1 中心更收的柔光
        four_point_star(),  # 2
        five_point_star(),  # 3
        twinkle(spark),  # 4
        ring(.13),  # 5 光环
        ring(.065),  # 6 细光环
        box(.95, .95),  # 7 纸片
        cell(np.ones((SIZE, SIZE))),  # 8 纯白
        cell(np.clip((.98 - abs(Y)) / .22, 0, 1)),  # 9 线条截面
        cell(np.where(abs(Y) < .5, .91, .25) * np.clip((1 - abs(Y)) / .15, 0, 1)),  # 10 电弧截面
        box(.95, .30),  # 11 短线
    ]


HOLE = [0, .43, .72, .92, 1]
RAMPS = [
    (['#4fffd988', '#019fbd95', '#18e9f38c', '#fffde9cc', '#27dfeca6', '#0b83abbd', '#abfff5b5'], None),  # 0 青薄纱
    (['#ff80e988', '#a4118d99', '#ef8af3ba', '#fffaecdf', '#ff8eacb9', '#992085be', '#ffe7e7af'], None),  # 1 粉薄纱
    (['#215589', '#126999', '#2bc5d3', '#aafffa', '#efffff'], HOLE),  # 2 青风眼
    (['#582577', '#942b92', '#ed6ea9', '#ffb9dc', '#fff5bd'], HOLE),  # 3 粉风眼
    (['#077f9e', '#40dfdc', '#e2fff7', '#25c9cb', '#097494'], None),  # 4 青缎
    (['#c02f83', '#fa70b1', '#ffe1ed', '#ff8abc', '#c44184'], None),  # 5 粉缎
    (['#a66035', '#ffbd68', '#fff9c6', '#ffb554', '#b35d38'], None),  # 6 金线
]


def color(text):
    parts = [int(text[i:i + 2], 16) / 255 for i in range(1, len(text), 2)]
    return parts if len(parts) == 4 else parts + [1]


def ramp(colors, at):
    values = np.array([color(text) for text in colors])
    at = np.linspace(0, 1, len(colors)) if at is None else at
    x = np.clip((np.arange(512) + .5 - 2) / 508, 0, 1)
    return np.stack([np.interp(x, at, values[:, k]) for k in range(4)], 1)


def build(spark):
    sheet = np.zeros((512, 512, 4))
    sheet[..., :3] = 1
    for i, image in enumerate(sprites(spark)):
        top, left = i // 4 * CELL, i % 4 * CELL
        sheet[top:top + CELL, left:left + CELL] = image
    for i, (colors, at) in enumerate(RAMPS):
        sheet[384 + 16 * i:400 + 16 * i] = ramp(colors, at)[None]
    return Image.fromarray((np.clip(sheet, 0, 1) * 255 + .5).astype('uint8'), 'RGBA')


def planner_image(planner, name):
    media = json.loads((planner / 'assets' / 'media.json').read_text(encoding='utf8'))
    return Image.open(io.BytesIO(base64.b64decode(media['stock'][media['map'][name]].split(',')[1])))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--planner', type=Path, required=True, help='HTML 策划先行版目录（含 assets/media.json）')
    parser.add_argument('--out', type=Path, required=True, help='输出的 png')
    options = parser.parse_args()
    build(planner_image(options.planner, 'spark')).save(options.out)
    print(options.out)
