# -*- coding: utf-8 -*-
"""
PDF 页面智能批量删除工具 - 核心处理引擎
设计原则：零 GUI 依赖，支持桌面端与未来 Web 网站 (FastAPI/Flask) 无缝复用。
"""

import os
import re
import unicodedata
from typing import List, Dict, Any, Tuple, Optional, Set
import openpyxl
from openpyxl.styles.colors import Color
import pypdf


def _is_pink_or_red(color_obj: Any) -> bool:
    """
    判断 openpyxl 的颜色对象是否为粉色、浅红或红色
    """
    if not color_obj:
        return False
    
    rgb_str = ""
    if hasattr(color_obj, 'rgb') and color_obj.rgb:
        rgb_str = str(color_obj.rgb)
    elif hasattr(color_obj, 'value') and color_obj.value:
        rgb_str = str(color_obj.value)
    
    if not rgb_str or rgb_str in ("00000000", "FFFFFFFF", "0"):
        return False
    
    # rgb 可能是 aarrggbb 格式 (8位) 或 rrggbb (6位)
    if len(rgb_str) == 8:
        rgb_str = rgb_str[2:]  # 去掉 alpha
        
    if len(rgb_str) == 6:
        try:
            r = int(rgb_str[0:2], 16)
            g = int(rgb_str[2:4], 16)
            b = int(rgb_str[4:6], 16)
            
            # 判断粉红/浅红/红色特征:
            # 1. R 分量明显高 (例如 > 180) 且 R > g + 25 且 R > b + 20 (偏红/粉)
            # 2. 浅粉色常见: (255, 192, 203), (244, 204, 204), (255, 199, 206)
            if r > 180 and (r - g > 25) and (r - b > 20):
                return True
            # 或者浅红/粉色调
            if r > g * 1.15 and r > b * 1.15 and r > 150:
                return True
        except ValueError:
            pass
            
    return False


def _is_strike_font(font_obj: Any) -> bool:
    """
    判断字体是否包含中划线（删除线）
    """
    if not font_obj:
        return False
    return bool(getattr(font_obj, 'strike', False))


class ExcelParser:
    """
    Excel 智能解析器：识别带中划线、粉红底色或标记作废的行
    """

    @staticmethod
    def parse_sequence(value):
        """Only explicit, positive, integral sequence numbers are page candidates."""
        if value is None or isinstance(value, bool):
            return None
        text = unicodedata.normalize('NFKC', str(value)).strip()
        match = re.fullmatch(r'(?:序号\s*[:：]?\s*|第\s*|No\.?\s*)?([0-9]+)(?:\.0+)?(?:\s*[号页])?', text, re.I)
        return int(match.group(1)) if match and int(match.group(1)) > 0 else None

    @staticmethod
    def select_items(items, match_mode):
        if match_mode not in ('auto', 'content', 'seq'):
            raise ValueError('未知页面匹配模式')
        # Mapping mode is independent of styling: all rows are available for review.
        return list(items) if match_mode == 'seq' else [it for it in items if it['is_deleted']]

    @classmethod
    def parse(cls, excel_path: str, sheet_name: Optional[str] = None) -> List[Dict[str, Any]]:
        wb = openpyxl.load_workbook(excel_path, data_only=True)
        sheet = wb[sheet_name] if sheet_name and sheet_name in wb.sheetnames else wb.active

        # 1. 扫描表头
        header_row_idx = None
        col_map = {}  # key -> 列索引 (1-based)
        
        for r_idx in range(1, min(10, sheet.max_row) + 1):
            row_values = [str(sheet.cell(r_idx, c_idx).value or '').strip() for c_idx in range(1, sheet.max_column + 1)]
            has_seq = any(re.fullmatch(r'序号|次序|页码|No\.?', v, re.I) for v in row_values)
            has_card = any(re.search(r'卡号|编号|卡牌|ID|Code', v, re.I) for v in row_values)
            has_player = any(re.search(r'选手|姓名|名字|名称|战队', v, re.I) for v in row_values)
            
            if has_seq or (has_card and has_player):
                header_row_idx = r_idx
                for c_idx, val in enumerate(row_values, start=1):
                    if re.fullmatch(r'序号|次序|页码|No\.?', val, re.I) and 'seq' not in col_map:
                        col_map['seq'] = c_idx
                    elif re.search(r'卡号|编号|卡牌', val, re.I) and 'card_id' not in col_map:
                        col_map['card_id'] = c_idx
                    elif re.search(r'战队|俱乐部|队伍', val, re.I) and 'team' not in col_map:
                        col_map['team'] = c_idx
                    elif re.search(r'选手|姓名|ID|成员', val, re.I) and 'player' not in col_map:
                        col_map['player'] = c_idx
                break

        # 如果没找到标准表头，默认第1行为表头，按列顺序
        if header_row_idx is None:
            header_row_idx = 0 if cls.parse_sequence(sheet.cell(1, 1).value) is not None else 1
            col_map = {'seq': 1, 'card_id': 2, 'team': 3, 'player': 4}

        results = []

        for r_idx in range(header_row_idx + 1, sheet.max_row + 1):
            cell_vals = [sheet.cell(r_idx, c).value for c in range(1, sheet.max_column + 1)]
            if all(v is None or str(v).strip() == '' for v in cell_vals):
                continue

            seq_val = sheet.cell(r_idx, col_map['seq']).value if 'seq' in col_map else None
            card_id_val = sheet.cell(r_idx, col_map['card_id']).value if 'card_id' in col_map else None
            team_val = sheet.cell(r_idx, col_map.get('team', 3)).value if 'team' in col_map else ''
            player_val = sheet.cell(r_idx, col_map.get('player', 4)).value if 'player' in col_map else ''

            parsed_seq = cls.parse_sequence(seq_val)

            has_strike = False
            has_pink_bg = False
            
            for c_idx in range(1, min(sheet.max_column + 1, 10)):
                cell = sheet.cell(r_idx, c_idx)
                if _is_strike_font(cell.font):
                    has_strike = True
                if cell.fill and _is_pink_or_red(cell.fill.fgColor):
                    has_pink_bg = True

            text_marked_del = False
            for v in cell_vals:
                if v and any(kw in str(v) for kw in ('作废', '已删除', '不要', '取消')):
                    text_marked_del = True
                    break

            is_del = has_strike or has_pink_bg or text_marked_del
            reasons = []
            if has_strike:
                reasons.append('中划线(删除线)')
            if has_pink_bg:
                reasons.append('粉红/红底色')
            if text_marked_del:
                reasons.append('作废文本标记')

            item = {
                'row_num': r_idx,
                'seq_num': parsed_seq,
                'seq_raw': '' if seq_val is None else str(seq_val),
                'card_id': str(card_id_val or '').strip(),
                'team': str(team_val or '').strip(),
                'player': str(player_val or '').strip(),
                'is_deleted': is_del,
                'delete_reasons': reasons
            }
            results.append(item)

        wb.close()
        return results


class PdfProcessor:
    """
    PDF 页面处理引擎
    """

    @classmethod
    def scan_pages(cls, pdf_path: str) -> List[Dict[str, Any]]:
        reader = pypdf.PdfReader(pdf_path)
        pages_info = []
        for idx, page in enumerate(reader.pages):
            try:
                txt = page.extract_text() or ''
            except Exception:
                txt = ''
            clean_txt = re.sub(r'\s+', ' ', txt).strip()
            pages_info.append({
                'page_idx': idx,
                'page_num': idx + 1,
                'text': clean_txt
            })
        return pages_info

    @classmethod
    def match_pages_to_delete(
        cls,
        pdf_path: str,
        delete_items: List[Dict[str, Any]],
        match_mode: str = 'auto',
        page_offset: int = 0
    ) -> List[Dict[str, Any]]:
        if match_mode not in ('auto', 'content', 'seq'):
            raise ValueError('未知页面匹配模式')
        if isinstance(page_offset, bool) or not isinstance(page_offset, int):
            raise ValueError('封面页偏移量必须是整数')
        reader = pypdf.PdfReader(pdf_path)
        total_pages = len(reader.pages)
        pages_info = [] if match_mode == 'seq' else cls.scan_pages(pdf_path)
        has_any_text = any(len(p['text']) > 3 for p in pages_info)

        results = []

        for item in delete_items:
            card_id = item.get('card_id', '').strip()
            player = item.get('player', '').strip()
            seq_num = ExcelParser.parse_sequence(item.get('seq_num'))
            
            matched_page = None
            match_reason = ''

            # 文本匹配优先
            if (match_mode in ('content', 'auto')) and has_any_text and (card_id or player):
                if card_id:
                    for p in pages_info:
                        if card_id.lower() in p['text'].lower():
                            matched_page = p['page_num']
                            match_reason = f'卡号精准匹配 [{card_id}]'
                            break

                if not matched_page and player:
                    clean_player = player.replace('·', '').replace(' ', '').lower()
                    for p in pages_info:
                        p_clean = p['text'].replace('·', '').replace(' ', '').lower()
                        if clean_player and clean_player in p_clean:
                            matched_page = p['page_num']
                            match_reason = f'选手姓名匹配 [{player}]'
                            break

            if not matched_page:
                if match_mode == 'content':
                    results.append({
                        'item': item,
                        'target_page_num': None,
                        'matched_by': '未在PDF中检索到该卡号/选手',
                        'status': 'not_found'
                    })
                    continue
                else:
                    if seq_num is None:
                        results.append({'item': item, 'target_page_num': None,
                                        'matched_by': '缺少有效的正整数序号，请检查 Excel 序号列',
                                        'status': 'not_found'})
                        continue
                    calc_page = seq_num + page_offset
                    if 1 <= calc_page <= total_pages:
                        matched_page = calc_page
                        match_reason = f'按序号映射 (序号 {seq_num} -> 第 {calc_page} 页)'
                    else:
                        results.append({
                            'item': item,
                            'target_page_num': None,
                            'matched_by': f'计算页码 {calc_page} 超出总页数 ({total_pages})',
                            'status': 'not_found'
                        })
                        continue

            results.append({
                'item': item,
                'target_page_num': matched_page,
                'matched_by': match_reason,
                'status': 'matched'
            })

        return results

    @classmethod
    def execute_delete(
        cls,
        input_pdf_path: str,
        output_pdf_path: str,
        pages_to_remove: Set[int]
    ) -> Dict[str, Any]:
        if os.path.normcase(os.path.realpath(input_pdf_path)) == os.path.normcase(os.path.realpath(output_pdf_path)):
            raise ValueError('输出路径不能与原 PDF 相同，请另存为新文件')
        if os.path.exists(output_pdf_path) and os.path.samefile(input_pdf_path, output_pdf_path):
            raise ValueError('输出路径指向原 PDF，请选择其他文件')
        reader = pypdf.PdfReader(input_pdf_path)
        writer = pypdf.PdfWriter()

        total_pages = len(reader.pages)
        if not pages_to_remove or any(isinstance(n, bool) or not isinstance(n, int) or not 1 <= n <= total_pages for n in pages_to_remove):
            raise ValueError('待删除页码必须是 PDF 范围内的正整数，且不能为空')
        deleted_count = 0
        retained_count = 0

        for idx, page in enumerate(reader.pages):
            page_num = idx + 1
            if page_num in pages_to_remove:
                deleted_count += 1
            else:
                writer.add_page(page)
                retained_count += 1

        with open(output_pdf_path, 'wb') as f_out:
            writer.write(f_out)

        return {
            'success': True,
            'original_pages': total_pages,
            'deleted_pages': deleted_count,
            'retained_pages': retained_count,
            'output_path': output_pdf_path
        }
