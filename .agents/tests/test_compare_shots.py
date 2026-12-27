"""compare_shots.py side / sheet：小张纯色分区图，断言拼图的尺寸与各格颜色。"""

import contextlib
import io
from pathlib import Path
import tempfile
import unittest

import workflow_testing  # unused-ok: 导入时把 .agents/scripts 放进 sys.path
from PIL import Image

import compare_shots

RED, GREEN, BLUE = (255, 0, 0), (0, 255, 0), (0, 0, 255)
BAND = compare_shots.LABEL_SIZE + compare_shots.GAP
GAP = compare_shots.GAP


class CompareShotsTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.output = self.root / "out.jpg"
        # 左红右绿 200x100；上蓝下红 120x240。
        self.wide = self.picture("wide.png", (200, 100), RED, GREEN, (100, 0))
        self.tall = self.picture("tall.png", (120, 240), BLUE, RED, (0, 120))

    def picture(self, name, size, first, second, split):
        image = Image.new("RGB", size, first)
        image.paste(second, (*split, *size))
        image.save(self.root / name)
        return str(self.root / name)

    def run_ok(self, *argv):
        with contextlib.redirect_stdout(io.StringIO()):
            compare_shots.main([*argv, "-o", str(self.output)])
        with Image.open(self.output) as image:
            return image.convert("RGB")

    def run_error(self, *argv):
        """返回报错文字；报错时不应留下输出文件。"""
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr), self.assertRaises(SystemExit) as caught:
            compare_shots.main([*argv, "-o", str(self.output)])
        self.assertNotIn(caught.exception.code, (0, None))
        self.assertFalse(self.output.exists())
        return stderr.getvalue() + str(caught.exception.code)

    def assert_color(self, image, point, expected):
        actual = image.getpixel(point)
        self.assertTrue(all(abs(a - b) <= 12 for a, b in zip(actual, expected)), f"{point}: {actual} != {expected}")

    def test_different_sizes_and_crops_line_up_at_one_height(self):
        image = self.run_ok("side", f"{self.wide}@100,0,100,50", f"{self.tall}@0,120,60,120", "--height", "80")
        # 100x50 放大到 160x80，60x120 缩小到 40x80；格宽取最大。
        self.assertEqual((160 * 2 + GAP, 80 + BAND), image.size)
        self.assert_color(image, (150, BAND + 75), GREEN)
        self.assert_color(image, (160 + GAP + 20, BAND + 75), RED)
        self.assert_color(image, (160 + GAP + 100, BAND + 40), (255, 255, 255))

    def test_sheet_takes_per_image_crop_and_height(self):
        image = self.run_ok("sheet", f"{self.wide}@0,0,50,50", self.tall, self.wide, "--columns", "2", "--height", "100")
        self.assertEqual((200 * 2 + GAP, (100 + BAND) * 2 + GAP), image.size)
        self.assert_color(image, (90, BAND + 90), RED)
        self.assert_color(image, (200 + GAP + 25, BAND + 25), BLUE)
        self.assert_color(image, (150, BAND * 2 + 100 + GAP + 50), GREEN)

    def test_images_without_own_crop_use_the_shared_one(self):
        image = self.run_ok("side", f"{self.wide}@100,0,100,50", self.wide, "--crop", "0,0,40,40")
        self.assertEqual((100 * 2 + GAP, 50 + BAND), image.size)
        self.assert_color(image, (90, BAND + 40), GREEN)
        self.assert_color(image, (100 + GAP + 20, BAND + 20), RED)
        self.assert_color(image, (100 + GAP + 60, BAND + 20), (255, 255, 255))

    def test_images_without_any_crop_are_whole(self):
        image = self.run_ok("side", f"{self.wide}@100,0,100,50", self.tall)
        self.assertEqual((120 * 2 + GAP, 240 + BAND), image.size)
        self.assert_color(image, (120 + GAP + 60, BAND + 200), RED)

    def test_scale_applies_after_own_crop(self):
        image = self.run_ok("side", f"{self.wide}@100,0,100,50", "--scale", "2")
        self.assertEqual((200, 100 + BAND), image.size)

    def test_at_sign_in_an_existing_file_name_is_not_a_crop(self):
        icon = self.picture("icon@2x.png", (40, 40), RED, GREEN, (20, 0))
        self.assertEqual((40, 40 + BAND), self.run_ok("side", icon).size)
        self.assertEqual((20, 20 + BAND), self.run_ok("side", f"{icon}@0,0,20,20").size)
        self.output.unlink()
        self.assertIn("没有图片 none@2x.png", self.run_error("side", "none@2x.png"))

    def test_out_of_range_crop_names_the_image(self):
        for crop in ("150,0,100,50", "-1,0,10,10"):
            message = self.run_error("side", self.tall, f"{self.wide}@{crop}")
            self.assertIn(f"裁剪框超出 {self.wide}（200x100）", message)
        self.assertIn(f"裁剪框超出 {self.tall}", self.run_error("side", self.wide, self.tall, "--crop", "0,0,200,100"))

    def test_malformed_crop_names_the_image(self):
        for crop in ("1,2,3", "1,2,3,4,5", "a,0,10,10", "0,0,0,10", "0,0,10,-1", ""):
            message = self.run_error("side", self.tall, f"{self.wide}@{crop}")
            self.assertIn(f"图片 {self.wide} 的裁剪框写 x,y,w,h", message)
        self.assertIn("--crop: 裁剪框写 x,y,w,h", self.run_error("side", self.wide, "--crop", "a,0,10,10"))

    def test_height_and_scale_are_exclusive(self):
        for command in ("side", "sheet"):
            message = self.run_error(command, self.wide, "--height", "80", "--scale", "1")
            self.assertIn("--height", message)
            self.assertIn("--scale", message)

    def test_height_must_be_a_positive_integer(self):
        for value in ("0", "-5", "1.5", "x"):
            self.assertIn("--height", self.run_error("side", self.wide, f"--height={value}"))


if __name__ == "__main__":
    unittest.main()
