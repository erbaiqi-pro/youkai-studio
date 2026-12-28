"""Check a completed result against a private, project-specific regression manifest."""
import argparse
import json
from pathlib import Path


def check_result(directory, case):
    result = json.loads((directory/"result.json").read_text(encoding="utf-8"))
    assert result["complete"] and result["options"].get("proof"), "需完整的效果图模式结果"
    for side in ("old", "new"):
        assert result[side]["sha256"] == case[side], "输入版本已变化，请新建记录并复核测试基准"
    pages = result["pages"]
    assert len(pages) == case["count"]
    for index, page in enumerate(pages, 1):
        assert page["old_page"] == page["new_page"] == index, index
        for name in ("old", "new", "diff"):
            file = (directory / page["images"][name]).resolve()
            assert file.parent == directory.resolve() and file.stat().st_size > 0
    detected = [p["old_page"] for p in pages if any(c["kind"] == "画面" and not c.get("common") for c in p["changes"])]
    assert detected == case["local_pages"], detected
    if "stroke_pages" in case:
        grouped=[p["old_page"] for p in pages if p["old_page"] not in detected
                 and any(c.get("stroke_shift") and c.get("common") for c in p["changes"])]
        assert grouped==case["stroke_pages"], grouped
        assert all(c["bbox"] and c["review"]=="pending" for p in pages for c in p["changes"] if c.get("stroke_shift"))
    if "brightened" in case:
        tone=[p["old_page"] for p in pages if p.get("tone",{}).get("median",0)>=2]
        assert tone==case["brightened"], tone
    if "priority_pages" in case:
        from test_pdf_core import Options
        from pdfcheck.review import priority
        assert [p["old_page"] for p in pages if priority(p)] == case["priority_pages"]
    if "merged_boxes" in case:
        groups=[c for c in result["document_changes"] if c.get("boxes")]
        assert len(groups)==1 and len(groups[0]["boxes"])==case["merged_boxes"]
        assert len(groups[0]["pages"])==len(pages)
        assert any(p.get("sampling") for p in pages)
    for number, state in case["status"].items():
        assert pages[int(number)-1]["status"] == state, number
    for number, field, low, high in case["motion"]:
        changes = pages[number-1]["changes"]
        assert any(not c.get("common") and field in (c.get("motion") or {}) and low <= c["motion"][field] <= high
                   for c in changes), (number, field)
    assert all(p.get("source_sizes") == case["source_sizes"] for p in pages)
    print("PASS", len(pages), "组页面。单页画面变化", detected)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    parser.add_argument("case", type=Path)
    args = parser.parse_args()
    check_result(args.directory, json.loads(args.case.read_text(encoding="utf-8")))

