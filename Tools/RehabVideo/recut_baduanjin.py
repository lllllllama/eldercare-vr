#!/usr/bin/env python3
"""Reproducible, frame-accurate Guoti recut. Requires FFmpeg and FFprobe.

Render and verify in outputs/rehab-recut first. --install backs up the old
MP4s before replacing their contents; Unity .meta files are never changed.
"""
from __future__ import annotations

import argparse
import concurrent.futures
import csv
import hashlib
import json
import shutil
import subprocess
from datetime import datetime
from pathlib import Path

FPS = 25
HANDLE = 3


def run(args):
    args = [str(a) for a in args]
    if Path(args[0]).stem.lower() == 'ffmpeg':
        args.insert(1, '-nostdin')
    result = subprocess.run(args, stdin=subprocess.DEVNULL, capture_output=True, check=True, timeout=180)
    return result.stdout


def probe(binary, path):
    return json.loads(run([binary, '-v', 'error', '-show_format', '-show_streams', '-of', 'json', path]))


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def render_segment(ffmpeg, source, output, item, source_duration):
    start, end = item['body_start_frame'] / FPS, item['body_end_frame'] / FPS
    read_start, read_end = max(0, start - HANDLE), min(source_duration, end + HANDLE)
    left_pad, right_pad = max(0, HANDLE - start), max(0, end + HANDLE - source_duration)
    duration = end - start + 2 * HANDLE
    outro = duration - HANDLE
    video = (f'fps={FPS},scale=960:544,setsar=1,'
             f'tpad=start_mode=clone:start_duration={left_pad:.6f}:'
             f'stop_mode=clone:stop_duration={right_pad + 0.08:.6f},'
             f'trim=duration={duration:.6f},setpts=PTS-STARTPTS,'
             f'fade=t=in:st=0:d=3,fade=t=out:st={outro:.6f}:d=3,format=yuv420p')
    # Padding occurs only at source edges. The source audio is never looped.
    audio = (f'aresample=44100,asetpts=PTS-STARTPTS,adelay={round(left_pad * 1000)}:all=1,'
             f'apad,atrim=duration={duration:.6f},'
             f"volume='if(lt(t,3),0.25+0.75*t/3,if(gt(t,{outro:.6f}),"
             f"1-0.75*(t-{outro:.6f})/3,1))':eval=frame")
    if left_pad:
        audio += ',afade=t=in:st=3:d=0.08'
    if right_pad:
        audio += f',afade=t=out:st={max(0, duration-right_pad-0.15):.6f}:d=0.15'
    target = output / item['file']
    run([ffmpeg, '-y', '-v', 'error', '-filter_threads', '1', '-ss', f'{read_start:.6f}', '-t', f'{read_end-read_start:.6f}',
         '-i', source, '-vf', video, '-af', audio, '-t', f'{duration:.6f}',
         '-c:v', 'libx264', '-preset', 'fast', '-tune', 'zerolatency', '-crf', '20', '-threads', '2',
         '-c:a', 'aac', '-b:a', '128k', '-ar', '44100', '-ac', '2', '-movflags', '+faststart', target])
    return {**item, 'pre_roll_seconds': HANDLE, 'post_roll_seconds': HANDLE,
            'source_read_start': read_start, 'source_read_end': read_end,
            'left_pad_seconds': left_pad, 'right_pad_seconds': right_pad,
            'expected_duration': duration, 'sha256': digest(target)}


def verify(ffmpeg, ffprobe, output, rows):
    for row in rows:
        path = output / row['file']
        data = probe(ffprobe, path)
        video = next(s for s in data['streams'] if s['codec_type'] == 'video')
        audio = next(s for s in data['streams'] if s['codec_type'] == 'audio')
        assert (video['width'], video['height'], video['codec_name'], video['r_frame_rate']) == (960, 544, 'h264', '25/1'), path
        assert audio['codec_name'] == 'aac' and audio['channels'] == 2, path
        assert abs(float(video['duration'])-row['expected_duration']) < 0.041, path
        run([ffmpeg, '-v', 'error', '-i', path, '-f', 'null', '-'])
        # Verify the authored clip starts and finishes black.
        for at in (0, row['expected_duration']-0.04):
            raw = run([ffmpeg, '-v', 'error', '-ss', f'{at:.6f}', '-i', path,
                       '-frames:v', '1', '-vf', 'scale=16:16,format=gray', '-f', 'rawvideo', 'pipe:1'])
            assert len(raw) == 256 and sum(raw)/len(raw) < 8, (path, at, 'fade endpoint')


def make_preview(ffmpeg, output, rows):
    # Three consecutive movements expose both the old contiguous-cut overlap
    # and the new full six-second recovery/preparation transition.
    selected = rows[3:6]
    concat = output / 'preview_concat.txt'
    concat.write_text(''.join("file '" + r['file'] + "'\n" for r in selected), encoding='utf-8')
    run([ffmpeg, '-y', '-v', 'error', '-f', 'concat', '-safe', '0', '-i', concat,
         '-c', 'copy', '-movflags', '+faststart', output / 'preview_three_movements.mp4'])


def install(root, output, rows):
    target = root / 'Assets/_Project/Videos/Rehab/Baduanjin/GuotiDetailed'
    backup = output / 'backup' / datetime.now().strftime('%Y%m%d_%H%M%S')
    backup.mkdir(parents=True)
    for row in rows:
        shutil.copy2(target / row['file'], backup / row['file'])
    for row in rows:
        shutil.copy2(output / row['file'], target / row['file'])
    shutil.copy2(output / 'recut_manifest.json', target / 'recut_manifest.json')
    print(f'Installed 30 MP4s; original MP4 backup: {backup}', flush=True)


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('--ffmpeg', default='ffmpeg')
    parser.add_argument('--ffprobe', default='ffprobe')
    parser.add_argument('--install', action='store_true')
    parser.add_argument('--verify-only', action='store_true')
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    source = root / '\u516b\u6bb5\u9526.mp4'
    output = root / 'outputs/rehab-recut'
    output.mkdir(parents=True, exist_ok=True)
    specification = json.loads(Path(__file__).with_name('baduanjin_recut_segments.json').read_text(encoding='utf-8'))
    assert len(specification['segments']) == 30
    duration = float(probe(args.ffprobe, source)['streams'][0]['duration'])
    if args.verify_only:
        manifest = json.loads((output / 'recut_manifest.json').read_text(encoding='utf-8'))
        rows = manifest['segments']
        assert manifest['source_sha256'] == digest(source), 'Source has changed'
    else:
        with concurrent.futures.ThreadPoolExecutor(max_workers=2) as pool:
            rows = list(pool.map(lambda r: render_segment(args.ffmpeg, source, output, r, duration), specification['segments']))
        for i, row in enumerate(rows):
            if i:
                prev = rows[i-1]
                row['overlap_with_previous_seconds'] = round(max(0, prev['source_read_end']-row['source_read_start']), 3)
                row['source_gap_from_previous_seconds'] = round(max(0, row['source_read_start']-prev['source_read_end']), 3)
            print(f"Rendered {row['file']} ({row['expected_duration']:.2f}s)", flush=True)
        manifest = {'source': source.name, 'source_sha256': digest(source), 'fps': FPS,
                    'transition_gain': 0.25, 'segments': rows}
        (output / 'recut_manifest.json').write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding='utf-8')
    with (output / 'recut_manifest.csv').open('w', encoding='utf-8-sig', newline='') as stream:
        fields = ['id', 'file', 'body_start_frame', 'body_end_frame', 'source_read_start', 'source_read_end',
                  'pre_roll_seconds', 'post_roll_seconds', 'expected_duration', 'reselected',
                  'overlap_with_previous_seconds', 'source_gap_from_previous_seconds']
        writer = csv.DictWriter(stream, fieldnames=fields, extrasaction='ignore')
        writer.writeheader()
        writer.writerows(rows)
    verify(args.ffmpeg, args.ffprobe, output, rows)
    make_preview(args.ffmpeg, output, rows)
    if args.install:
        install(root, output, rows)
    print('All 30 recuts verified.', flush=True)


if __name__ == '__main__':
    main()
