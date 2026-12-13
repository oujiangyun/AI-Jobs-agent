"""从 Chrome Recorder 导出文件读取操作和定位器，无需启动浏览器。"""

import argparse
import json
from pathlib import Path


def locator_type(selector: str) -> str:
    """保留 Chrome Recorder 对混合定位器的类型标记。"""
    for prefix in ("aria/", "text/", "xpath/", "pierce/"):
        if selector.startswith(prefix):
            return prefix.removesuffix("/")
    return "css"


def read_steps(recording: dict) -> list[dict]:
    steps = recording.get("steps")
    if not isinstance(steps, list):
        raise ValueError("需要 Chrome Recorder 导出的 JSON，根节点应包含 steps 数组。")

    result = []
    for index, step in enumerate(steps, start=1):
        if not isinstance(step, dict):
            raise ValueError(f"第 {index} 步需要是 JSON 对象。")
        sequences = []
        for path in step.get("selectors") or []:
            # 多段定位器可能跨 DOM 边界，不拼成单个 CSS。
            if isinstance(path, str):
                path = [path]
            if isinstance(path, list) and path and all(isinstance(part, str) for part in path):
                sequences.append([{"type": locator_type(part), "selector": part} for part in path])
        frame = step.get("frame")
        result.append({
            "step": index,
            "action": step.get("type"),
            "selectors": sequences,
            "frame": frame if isinstance(frame, list) and all(type(part) is int for part in frame) else [],
            # 输入值和导航地址可能含用户数据，不输出原文。
            "hasInputValue": "value" in step,
            "hasNavigationUrl": "url" in step,
        })
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("recording", type=Path)
    args = parser.parse_args()
    try:
        recording = json.loads(args.recording.read_text(encoding="utf-8-sig"))
        if not isinstance(recording, dict):
            raise ValueError("录制文件根节点必须是 JSON 对象。")
        output = read_steps(recording)
    except (OSError, ValueError) as exc:
        parser.exit(2, f"无法读取录制步骤：{exc}\n")
    print(json.dumps(output, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
