#!/usr/bin/env python3
"""Render merged previews (v1: 13 parts; v2: 11 parts). Never installs into Assets."""
from __future__ import annotations

import argparse
import concurrent.futures
import csv
import json
from pathlib import Path

from recut_baduanjin import digest, probe, render_segment, run, verify


# Each group is a single continuous interval from the original video. Avoid
# concatenating the old faded clips: that would retain their internal rests.
# Choose later complete left-side demonstrations to avoid replaying the exact
# source audio already consumed by the preceding right-side outro.
GROUPS = [
    ('00_preparation', '无极桩与抱球预备', [0, 1], 12.00, 39.28),
    ('01_lift_heaven', '两手托天理三焦（完整六遍）', [2], 39.28, 134.00),
    ('02_right_bow', '右开弓与并步回收', [3, 4], 137.44, 150.96),
    ('03_left_bow', '左开弓与并步回收', [5, 6], 181.80, 196.64),
    ('04_right_lift_lower', '右上举与下落复位', [7, 8], 225.80, 237.12),
    ('05_left_lift_lower', '左上举与下落复位', [9, 10], 261.20, 273.12),
    ('06_right_look_return', '右后瞧与转正', [11, 12], 298.36, 309.80),
    ('07_left_look_return', '左后瞧与转正', [13, 14], 333.80, 346.96),
    ('08_sway_both_sides', '摇头摆尾（准备与左右完整示范）', [15, 16, 17], 368.68, 457.48),
    ('09_bend_reach_return', '两手攀足（完整六遍与收回）', [18, 19, 20, 21, 22], 470.00, 595.32),
    ('10_punch_both_sides', '攒拳（准备、左右出拳与复位）', [23, 24, 25, 26], 595.32, 655.40),
    ('11_heel_raises', '背后七颠（完整七遍）', [27], 655.40, 703.36),
    ('12_closing', '双手抱腹与收势调息', [28, 29], 703.36, 726.00),
]


def concatenate(ffmpeg, output, rows, name):
    listing = output / (name + '_concat.txt')
    listing.write_text(''.join("file '" + row['file'] + "'\n" for row in rows), encoding='utf-8')
    run([ffmpeg, '-y', '-v', 'error', '-f', 'concat', '-safe', '0', '-i', listing,
         '-c', 'copy', '-movflags', '+faststart', output / (name + '.mp4')])


def render_two_cycles(ffmpeg, source, output, item):
    """Do not let repetition three leak into the three-second recovery tail.

    Punching also needs the original final return from horse stance. Join its
    matching fists-at-waist pose with a two-frame audio/video crossfade.
    The recovery holds the completed pose, fades to black and contains silence;
    no source action/voice after repetition two is played or looped.
    """
    number = item['id']
    spans = {1: [(36.28, 73.20)],
             10: [(592.32, 634.40), (650.44, 655.40)],
             11: [(652.40, 667.20)]}[number]
    args = [ffmpeg, '-y', '-v', 'error', '-filter_complex_threads', '1']
    filters = []
    for i, (start, end) in enumerate(spans):
        args += ['-ss', str(start), '-t', str(end-start), '-i', source]
        filters += [f'[{i}:v]fps=25,scale=960:544,setsar=1,settb=AVTB,setpts=PTS-STARTPTS[v{i}]',
                    f'[{i}:a]aresample=44100,asetpts=PTS-STARTPTS[a{i}]']
    media_duration = sum(end-start for start, end in spans)
    if len(spans) == 2:
        offset = spans[0][1]-spans[0][0]-0.08
        filters += [f'[v0][v1]xfade=transition=fade:duration=0.08:offset={offset:.6f}[joinedv]',
                    '[a0][a1]acrossfade=d=0.08:c1=tri:c2=tri[joineda]']
        video_in, audio_in = 'joinedv', 'joineda'
        media_duration -= 0.08
    else:
        video_in, audio_in = 'v0', 'a0'
    media_duration = round(media_duration*25)/25
    duration = media_duration + 3
    filters += [f'[{video_in}]tpad=stop_mode=clone:stop_duration=3.08,trim=duration={duration:.6f},'
                f'fade=t=in:st=0:d=3,fade=t=out:st={media_duration:.6f}:d=3,format=yuv420p[v]',
                f"[{audio_in}]volume='if(lt(t,3),0.25+0.75*t/3,1)':eval=frame,"
                f'afade=t=out:st={media_duration-0.15:.6f}:d=0.15,apad,atrim=duration={duration:.6f}[a]']
    target = output/item['file']
    run(args + ['-filter_complex', ';'.join(filters), '-map', '[v]', '-map', '[a]',
                '-t', str(duration), '-c:v', 'libx264', '-preset', 'fast', '-tune', 'zerolatency',
                '-crf', '20', '-threads', '2', '-c:a', 'aac', '-b:a', '128k', '-ar', '44100',
                '-ac', '2', '-movflags', '+faststart', target])
    return {**item, 'source_spans': spans, 'source_read_start': spans[0][0],
            'source_read_end': spans[-1][1], 'pre_roll_seconds':3, 'post_roll_seconds':3,
            'expected_duration':duration, 'cycles':2, 'recovery_mode':'hold_final_pose_and_silent_fade',
            'sha256':digest(target)}


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('--ffmpeg', default='ffmpeg')
    parser.add_argument('--ffprobe', default='ffprobe')
    parser.add_argument('--revision', type=int, choices=(1, 2), default=2)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    source = root / '八段锦.mp4'
    output = root / ('outputs/rehab-merged-preview' if args.revision == 1 else 'outputs/rehab-merged-preview-v2')
    output.mkdir(parents=True, exist_ok=True)
    duration = float(next(s for s in probe(args.ffprobe, source)['streams'] if s['codec_type'] == 'video')['duration'])
    specs = [dict(id=i, file=filename+'.mp4', title=title, original_ids=old,
                  body_start_frame=round(start*25), body_end_frame=round(end*25))
             for i, (filename, title, old, start, end) in enumerate(GROUPS)]
    assert sorted(j for row in specs for j in row['original_ids']) == list(range(30))
    if args.revision == 2:
        specs = [row for row in specs if row['id'] not in (8, 9)]
        updates = {1:('两手托天理三焦（前两遍）',73.20),
                   10:('攒拳（左右各两遍，含结束复位）',634.40),
                   11:('背后七颠（仅前两遍）',667.20)}
        for row in specs:
            if row['id'] in updates:
                row['title'],end = updates[row['id']]
                row['body_end_frame'] = round(end*25)
    def render(row):
        if args.revision == 2 and row['id'] in (1,10,11):
            return render_two_cycles(args.ffmpeg, source, output, row)
        return render_segment(args.ffmpeg, source, output, row, duration)
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
        rows = list(pool.map(render, specs))
    for i, row in enumerate(rows):
        row['body_seconds'] = round(row['expected_duration']-6,2)
        row['overlap_with_previous_seconds'] = 0 if not i else round(max(0, rows[i-1]['source_read_end']-row['source_read_start']), 3)
        print(f"Rendered {row['file']}: {row['expected_duration']:.2f}s", flush=True)
    verify(args.ffmpeg, args.ffprobe, output, rows)
    concatenate(args.ffmpeg, output, rows[2:4], 'preview_right_left_bow')
    concatenate(args.ffmpeg, output, rows, 'preview_all_'+str(len(rows)))
    if args.revision == 2:
        concatenate(args.ffmpeg, output, [r for r in rows if r['id'] in (1,10,11)], 'preview_changed_01_10_11')
    manifest = {'source':source.name, 'source_sha256':digest(source), 'preview_only':True,
                'revision':args.revision, 'removed_previous_ids':[] if args.revision==1 else [8,9],
                'segment_count':len(rows), 'preparation_seconds':3, 'recovery_seconds':3,
                'total_seconds':round(sum(r['expected_duration'] for r in rows),2), 'segments':rows}
    (output/'merged_manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2), encoding='utf-8')
    fields=['id','title','file','original_ids','body_seconds','expected_duration','source_read_start','source_read_end','overlap_with_previous_seconds']
    with (output/'merged_manifest.csv').open('w',encoding='utf-8-sig',newline='') as f:
        writer=csv.DictWriter(f,fieldnames=fields,extrasaction='ignore');writer.writeheader();writer.writerows(rows)
    lines=[f'# 合并预览：{len(rows)} 段（第 {args.revision} 版）', '',
           '沿用上一版编号，第二版删除 08、09，其余编号不前移。',
           '仅段首、段尾保留各 3 秒渐亮准备／渐黑调息；未修改 Assets 中的视频和 Unity 训练逻辑。', '',
           '| 新编号 | 动作 | 原编号 | 主体秒数 | 成品秒数 |', '| --- | --- | --- | ---: | ---: |']
    for row in rows:
        lines.append(f"| {row['id']:02d} | {row['title']} | {', '.join(f'{i:02d}' for i in row['original_ids'])} | {row['body_seconds']:.2f} | {row['expected_duration']:.2f} |")
    if args.revision == 2:
        lines += ['', '01：仅前两遍；10：仅前两轮左右出拳，再接原片结束复位；11：仅前两遍提踵。',
                  '10 的复位衔接使用 0.08 秒画面／原声交叉淡化，第三轮已排除。',
                  '01、10、11 在动作结束后定格回位画面渐黑；原声在结束点淡出，尾部静音，不带入第三遍动作或口令。',
                  '其他八段的内容和过渡保持第一版设置，不修改 Unity 场景或训练代码。']
    else:
        lines += ['', '托天、攀足、七颠保留原片完整遍数。']
    (output/'合并说明.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    print(json.dumps({'verified_segments':len(rows),'total_seconds':manifest['total_seconds'],
                      'bow_preview_seconds':sum(r['expected_duration'] for r in rows[2:4])}),flush=True)


if __name__ == '__main__':
    main()
