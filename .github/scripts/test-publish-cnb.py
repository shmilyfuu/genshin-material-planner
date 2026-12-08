import importlib.util
from pathlib import Path
import unittest
spec = importlib.util.spec_from_file_location("publisher", Path(__file__).with_name("publish-cnb.py"))
p = importlib.util.module_from_spec(spec)
spec.loader.exec_module(p)

def record(v):
    pre = v.count(".") == 3
    name = "GenshinPlanner-WebView2-v" + v + ("-test" if pre else "") + "-win-x64.zip"
    return {"tag_name": p.PROJECT + "-v" + v, "draft": False, "prerelease": pre,
            "assets": [{"name": n, "digest": "sha256:" + "a"*64, "size": 10} for n in (name, name+".sha256")]}

class Retention(unittest.TestCase):
    def test_numeric_channel_order(self):
        rows = [record(v) for v in ("0.6.8","0.6.9","0.6.10","0.6.11","0.6.11.1","0.6.11.2","0.6.11.9","0.6.11.10")]
        kept = [r["tag_name"] for r in p.retained(rows)]
        self.assertEqual(set(kept), {p.PROJECT+"-v"+v for v in ("0.6.9","0.6.10","0.6.11","0.6.11.2","0.6.11.9","0.6.11.10")})
    def test_channel_tags(self):
        self.assertEqual(p.channel_tag(False),p.PROJECT)
        self.assertEqual(p.channel_tag(True),p.PROJECT+"-test")
    def test_reject_cross_project(self):
        r = record("0.6.4")
        r["tag_name"] = "other-v0.6.4"
        with self.assertRaises(RuntimeError): p.retained([r])
    def test_reject_duplicate(self):
        with self.assertRaises(RuntimeError): p.retained([record("0.6.4")]*2)

if __name__ == "__main__": unittest.main()
