"""Build the illustrated PDF and offline HTML from unchanged PICO screenshots.

Requires reportlab, Pillow and PyMuPDF. Local screenshots are archived in
outputs/user-manual-sources; only cropped, numbered document figures are published.
No Unity scenes or application code are modified.
"""
from pathlib import Path
from io import BytesIO
import hashlib
import html
import json
import re
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tmp/pdfs/deps'))
from PIL import Image
import fitz
from reportlab.pdfgen import canvas
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.colors import HexColor, white, black
from reportlab.lib.pagesizes import A4
from reportlab.platypus import Paragraph, Table, TableStyle
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.utils import ImageReader

DOC = ROOT / 'Documentation/UserManual'
FIG = DOC / 'images'
SRC = ROOT / 'outputs/user-manual-sources'
QA = ROOT / 'tmp/pdfs/user-manual'
PDF = ROOT / 'output/pdf/PICO康养应用图文使用手册.pdf'
DATE = '2026-11-13'
TEAL = HexColor('#176B70')
GRAY = HexColor('#536168')
LIGHT = HexColor('#E9F1F1')


def supplied(time):
    return next(SRC.glob('Screenshot_com.Lama.PicoElderCareVR_2026.05.17-' + time + '*')).name


# Crop coordinates refer to the original screenshot pixels. PICO ADB captures
# contain two eyes; all rectangles below stay wholly within the left eye.
FIGURES = {
    'home': ('home-raw.png', (420, 870, 1730, 1675), [(1, .13, .63), (2, .38, .60), (3, .26, .75), (4, .55, .88)]),
    'rehab-select': ('rehab-select-raw.png', (720, 455, 1780, 1125), [(1, .27, .68), (2, .70, .70), (3, .13, .87)]),
    'rehab-ready': ('rehab-ready-raw.png', (1370, 570, 2045, 1140), [(1, .40, .76), (2, .76, .85), (3, .18, .70)]),
    'rehab-playing': ('rehab-playing-raw.png', (120, 300, 1980, 1170), [(1, .24, .22), (2, .78, .30)]),
    'rehab-result': (supplied('03.34.36'), (670, 535, 1315, 1015), [(1, .49, .77)]),
    'games': (supplied('03.34.45'), (725, 625, 1310, 1040), [(1, .14, .68), (2, .46, .72), (3, .77, .76), (4, .12, .78)]),
    'pingpong-ready': (supplied('03.34.49'), (560, 570, 1095, 1055), [(1, .19, .48), (2, .50, .51), (3, .49, .66), (4, .61, .83)]),
    'pingpong-overview': (supplied('03.34.53'), (85, 650, 1910, 1870), [(1, .44, .13), (2, .83, .71)]),
    'pingpong-compact': (supplied('03.34.53'), (605, 665, 905, 850), [(1, .10, .76), (2, .57, .78), (3, .72, .78), (4, .89, .78)]),
    'archery': (supplied('03.35.19'), (270, 405, 815, 975), [(1, .49, .65), (2, .20, .72), (3, .49, .74), (4, .80, .84), (5, .83, .74)]),
    'archery-action': (supplied('03.35.19'), (350, 650, 1890, 1580), []),
    'darts': (supplied('03.35.33'), (35, 330, 790, 1110), [(1, .57, .67), (2, .60, .76), (3, .81, .86), (4, .86, .76)]),
    'darts-action': (supplied('03.35.33'), (760, 690, 1510, 1700), []),
    'tracker': (supplied('03.44.12'), (520, 605, 1260, 1070), [(1, .77, .29), (2, .20, .69), (3, .42, .70), (4, .21, .80)]),
    'tracker-system': (next(SRC.glob('Screenshot_com.pvr.swift*')).name, (480, 570, 1255, 1180), [(1, .66, .57), (2, .78, .60)]),
    'exit': (supplied('03.35.43'), (720, 720, 1225, 1010), [(1, .16, .75), (2, .80, .75)]),
    'video-drag': ('rehab-playing-raw.png', (120, 300, 1100, 1130), [(1, .30, .19)]),
    'pingpong-drag': (supplied('03.34.49'), (560, 570, 1095, 1055), [(2, .79, .15)]),
    'rehab-select-drag': ('rehab-select-raw.png', (720, 455, 1780, 690), [(3, .48, .24)]),
}


def fonts():
    pdfmetrics.registerFont(TTFont('YaHei', 'C:/Windows/Fonts/msyh.ttc', subfontIndex=0))
    pdfmetrics.registerFont(TTFont('YaHeiBold', 'C:/Windows/Fonts/msyhbd.ttc', subfontIndex=0))


def figure(name, spec):
    filename, crop, pins = spec
    path = SRC / filename
    im = Image.open(path)
    x0, y0, x1, y1 = crop
    assert 0 <= x0 < x1 <= im.width and 0 <= y0 < y1 <= im.height, name
    if im.width == im.height * 2:
        assert x1 <= im.width // 2, 'Do not mix the two eyes'
    width = 1000
    height = width * (y1-y0) / (x1-x0)
    buf = BytesIO()
    c = canvas.Canvas(buf, pagesize=(width, height))
    c.saveState()
    clip = c.beginPath(); clip.rect(0, 0, width, height); c.clipPath(clip, stroke=0)
    scale = width / (x1-x0)
    c.drawImage(ImageReader(im), -x0*scale, (y1-im.height)*scale,
                width=im.width*scale, height=im.height*scale)
    c.restoreState()
    for number, u, v in pins:
        x, y = u*width, (1-v)*height
        c.setFillColor(white); c.setStrokeColor(TEAL); c.setLineWidth(3)
        c.circle(x, y, 22, fill=1, stroke=1)
        c.setFont('YaHeiBold', 25); c.setFillColor(TEAL)
        c.drawCentredString(x, y-9, str(number))
    c.save()
    pdf = fitz.open(stream=buf.getvalue(), filetype='pdf')
    pdf[0].get_pixmap(alpha=False).save(FIG / (name + '.png'))
    return dict(file=filename, sha256=hashlib.sha256(path.read_bytes()).hexdigest(), crop=list(crop),
                pins=pins, source='PICO 实机截图', transformations='仅裁取操作区域并叠加编号，不替换或重绘界面')


def controller_figure():
    buf = BytesIO(); c = canvas.Canvas(buf, pagesize=(1000, 410))
    c.setFillColor(white); c.rect(0, 0, 1000, 410, fill=1, stroke=0)
    # Generic side view: the purpose is to distinguish the finger actions,
    # rather than to reproduce a particular controller's industrial design.
    c.setFillColor(HexColor('#EDF1F2')); c.setStrokeColor(GRAY); c.setLineWidth(3)
    c.ellipse(300, 240, 470, 360, fill=1)
    c.roundRect(335, 65, 100, 210, 38, fill=1)
    c.setFillColor(HexColor('#D97723')); c.roundRect(433, 230, 34, 61, 9, fill=1)
    c.setFillColor(TEAL); c.roundRect(324, 150, 22, 65, 7, fill=1)
    c.setFillColor(white); c.circle(380, 307, 16, fill=1)
    def label(n, x, y, title, text, tx, ty):
        c.setStrokeColor(TEAL); c.setLineWidth(2)
        c.line(x+270 if x<100 else x, y+18 if x<100 else y-6, tx, ty)
        c.setFillColor(TEAL); c.circle(x, y, 17, fill=1, stroke=0)
        c.setFillColor(white); c.setFont('YaHeiBold', 19); c.drawCentredString(x, y-7, str(n))
        c.setFillColor(black); c.setFont('YaHeiBold', 23); c.drawString(x+28, y-6, title)
        c.setFont('YaHei', 20); c.drawString(x+28, y-37, text)
    label(1, 555, 273, '扳机键  食指按', '轻按并松开一次  点击按钮', 450, 260)
    label(2, 36, 164, '握持键  中指按', '按住抓取  松开释放', 333, 180)
    label(3, 555, 363, 'PICO 系统键', '返回或呼出系统界面', 380, 307)
    c.setFillColor(GRAY); c.setFont('YaHei', 17)
    c.drawCentredString(500, 20, '按键位置示意  手柄外形和系统键位置请以设备实物为准')
    c.save(); doc = fitz.open(stream=buf.getvalue(), filetype='pdf')
    doc[0].get_pixmap(alpha=False).save(FIG/'controller.png')


# Each page describes one task. The circled numbers are repeated in the prose.
# Captions explicitly distinguish screenshot state from recommended settings.
PAGES = [
 dict(title='PICO 康养应用图文使用手册', intro='第一次使用，也可以按图完成。先读第 2 页认识按键，再从首页选择想体验的功能。',
      image='home', caption='PICO 实机首页。图中的姓名、天气和时间是界面示例。', maxh=245,
      blocks=[('sub','第一次使用按这条顺序'),
              ('steps',['清理伸手和挥臂会碰到的物品，确认设备有电，套好手柄腕带。',
                        '戴好头显，打开 PicoElderCareVR。用射线对准按钮，轻按一次扳机键。',
                        '想跟练，点击首页“康复运动”；想玩球或投掷，点击“健康运动”。',
                        '结束时先停止动作，返回首页，再点击关闭图标并确认退出。']),
              ('note','适用范围：当前 11 段八段锦流程，以及太极、乒乓球、射箭和飞镖。没有腕部传感器，也可以先用双手柄体验。'),
              ('nav','按键与准备 2  |  首页 3  |  康复 4-7  |  健康游戏 8-12  |  传感器 13-14  |  退出 15  |  常见问题 16  |  陪同检查 17  |  拖动与复位 18-20  |  按钮与数据 21-28  |  训练内容 29-30')]),
 dict(title='先认按键 再戴好设备', intro='扳机键负责“点一下”，握持键负责“拿住”。不用摇杆移动，也不需要在房间里追球。',
      image='controller', caption='示意图按手指位置帮助辨认按键，不是设备实物照片。', maxh=205,
      blocks=[('steps',['确认头显、左右手柄都有电，腕带分别套在左右手腕并收紧。',
                        '拿稳手柄：食指放在前方扳机键，中指放在侧面握持键。',
                        '清理周围空间，按头显提示设置安全边界；第一次使用请让陪同人员在旁协助。',
                        '坐着体验时使用稳定、不会旋转的座椅；轮椅先锁好刹车。']),
              ('sub','先练习一次点击'),
              ('p','抬起一只手柄，让射线落在按钮上。看到按钮高亮后，轻按并松开食指的扳机键。切换页面后先等几秒，不要连续按。'),
              ('note','不舒服就停止：出现头晕、疼痛或失去平衡时，先停止动作并站稳或坐稳，再请陪同人员协助。应用分数仅供体验反馈，不能代替专业评估。')]),
 dict(title='打开应用 看懂首页', intro='本手册默认应用已经安装。找不到应用时，请工作人员先完成安装。', image='home',
      caption='① 健康运动  ② 康复运动  ③ 设置  ④ 关闭图标', maxh=285,
      blocks=[('steps',['在 PICO 系统应用列表中找到“PicoElderCareVR”，用射线对准图标后按扳机键打开。',
                        '面向准备好的空旷方向，保持头部自然朝前片刻，让首页出现在面前。',
                        '点击①“健康运动”的“开始体验”，进入乒乓球、射箭和飞镖选择页。',
                        '点击②“康复运动”的“开始训练”，进入八段锦和太极选择页。']),
              ('p','③“设置”用于连接腕部传感器。只用手柄时可以跳过。④“×”用于退出应用，操作见第 15 页。'),
              ('note','“VR 旅游”“往日时光”“我的健康”“排行榜”等灰色或“待接入”入口尚未开放。只把射线停在卡片上不会进入，仍需按一次扳机键。')]),
 dict(title='选择康复项目', intro='首页点“康复运动”，再选择八段锦或太极。进入训练页后，还要再点一次“开始”。',
      image='rehab-select', caption='① 八段锦开始训练  ② 太极开始训练  ③ 返回上一页', maxh=300,
      blocks=[('steps',['想跟练八段锦，点击①橙色“开始训练”。当前流程共 11 段，界面标注约 5 分钟。',
                        '想体验太极，点击②绿色“开始训练”。',
                        '只想返回首页，点击③“返回上一页”。']),
              ('note','点击卡片按钮后，先等训练页出现。看到视频窗口和训练面板，还不代表已经开始；下一步要点击训练页的“开始”。')]),
 dict(title='站稳准备 点击训练页的开始', intro='训练圈会放到当前站立或就坐的位置。准备时双手自然放松，先不要跟练。',
      image='rehab-ready', caption='训练准备页：① 开始  ② 返回  ③ 重新对准。开始前视频窗口可能是黑色。', maxh=290,
      blocks=[('steps',[
                        '进入后保持在训练圈中心，双手握稳手柄、自然放松。若面板方向不合适，面向空旷方向点击“重新对准”。',
                        '点击准备页的①“开始”。先等待约 5 秒准备，再等待约 3 秒渐亮倒计时。',
                        '看到“正在记录自然姿态”时保持自然站稳或坐稳，等待提示后跟练。']),
              ('note','“请放好手柄”是指把手柄握稳、双臂自然放好。使用手柄追踪时，不要把手柄放到地上。')]),
 dict(title='跟着视频练习 变暗时调息', intro='视频开始后，跟随示范缓慢完成动作。不需要反复点“开始”，也不用为了分数强行动作。',
      image='rehab-playing', caption='① 视频示范窗口  ② 训练面板。当前图片来自实机正常播放时。', maxh=245,
      blocks=[('sub','一个片段会这样播放'),
              ('p','准备 3 秒：画面逐渐亮起，声音恢复。\n动作主体：跟着视频做，面板倒计时变化，系统记录可观察动作。\n调息 3 秒：画面逐渐变暗、声音减小，放松并自然呼吸。随后自动进入下一段。'),
              ('steps',['主要看①视频动作，必要时看②面板上的动作名称、剩余时间和提示。',
                        '看到“动作已达标，请继续跟随视频练习”，继续跟随当前片段，不需要再次点击。',
                        '末尾渐黑是调息效果；下一段准备时会渐亮。准备与调息不计分，也不会额外重复等一轮。']),
              ('note','当前八段锦共 11 段，视频总长约 4 分 42 秒。托天、提踵各两遍，出拳左右各两遍；同侧展开与回收已合在同一段。实际用时会随暂停和准备时间增加。')]),
 dict(title='需要休息 怎样返回与结束', intro='先停下动作，站稳或坐稳。不要为了触发暂停故意快速走出训练圈。', image='rehab-result',
      caption='训练结果页实机截图。①“返回选择”回到八段锦与太极选择页。', maxh=230,
      blocks=[('sub','训练中停住了'),
              ('p','离开训练圈或追踪不稳定时，训练可能暂停。看到“请回到训练圈内”时，在陪同人员协助下回到中心并保持稳定，等待恢复。'),
              ('sub','想提前结束'),
              ('p','点击训练面板的“返回”。视频会停止，回到训练项目选择页。提前返回表示取消本次训练，不等同于正常完成。'),
              ('sub','全部动作完成后'),
              ('steps',['等待最后一段调息结束，应用自动显示结果页。',
                        '结果会保存到头显本机。点击①“返回选择”可换项目或重新训练。',
                        '需要回首页，再点击选择页的“返回上一页”。']),
              ('note','完成度是本次体验反馈，不是健康诊断。头显与双手追踪不能完整判断脚部、膝部或步法。')]),
 dict(title='选择健康游戏', intro='首页点击“健康运动”的“开始体验”，就会进入这个选择页。', image='games',
      caption='① 乒乓球  ② 射箭  ③ 飞镖  ④ 返回上一页', maxh=285,
      blocks=[('steps',['想接球，点击①乒乓球卡片上的“开始运动”，右手柄会作为球拍。',
                        '想拉弓，点击②射箭的“开始运动”，进入后按面板提示搭弦。',
                        '想投镖，点击③飞镖的“开始运动”，按住抓取键后向前挥动并松开。',
                        '想回首页，点击④“返回上一页”。']),
              ('sub','先看清按钮 再按扳机'),
              ('p','页面下方即使写着“停留即可选择”，实际仍需射线对准按钮并按一次扳机键。点击后等待场景切换，不要连续按。'),
              ('note','面板上的“约几分钟”是体验估计，不是必须坚持的时长。需要休息时先停止动作，再用各项目的返回按钮退出。')]),
 dict(title='乒乓球 先选难度再开始', intro='右手柄就是球拍，移动右手即可移动球拍。系统会自动发球，不需要自己发球。', image='pingpong-ready',
      caption='① 降低难度  ② 提高难度  ③ 开始训练  ④ 退出返回。图中“挑战”是截图状态。', maxh=300,
      blocks=[('steps',['进入后面向球桌，确认右手附近有球拍，周围可以安全挥臂。',
                        '第一次建议用①“−”调到“适中”。②“＋”会提高难度。',
                        '点击③“开始训练”，面板会缩小，系统开始连续发球。',
                        '等球过网后，右手做短而平稳的挥拍动作。漏接不用捡球，等待下一球。']),
              ('p','“重置数据”会清空当前显示的统计。想离开时点击④“退出返回”，回到健康游戏选择页。'),
              ('note','球桌和球都是虚拟物体，不要伸手倚靠球桌，也不要追赶落到真实地面的球。')]),
 dict(title='乒乓球 训练中怎样暂停', intro='训练开始后只显示小面板，把注意力放在来球和舒适挥拍上。', image='pingpong-overview',
      caption='① 训练小面板  ② 右手球拍。漏接后系统会继续发球。', maxh=205,
      image2='pingpong-compact', caption2='小面板放大：① 暂停训练  ②“…”展开  ③“重”重置数据  ④ 房屋图标退出返回', maxh2=125,
      blocks=[('steps',['需要休息，点击①“暂停训练”；暂停后点击“继续训练”恢复。',
                        '需要完整面板，点击②“…”；完整面板的“收”可再次缩小。',
                        '③“重”会清零统计；只是想休息时不用点它。',
                        '结束时先停下挥拍，点击④房屋图标或完整面板的“退出返回”。']),
              ('note','球桌方向不合适时，先退出到健康游戏选择页，面向新的空旷方向后重新进入。不要移动真实桌椅来追赶虚拟球桌。')]),
 dict(title='射箭 按住搭弦 拉开后松手', intro='默认左手持弓、右手拉弦。先看面板的“持弓手”，另一只手负责拉弦。', image='archery',
      caption='① 目标距离  ② 辅助瞄准  ③ 持弓手  ④ 返回健康游戏  ⑤ 重新对准', maxh=270,
      blocks=[('steps',['站稳或坐稳，左手自然抬起，让虚拟弓朝向靶位。',
                        '右手柄先靠近弓弦搭箭位置，再按住握持键或扳机键。',
                        '保持按住，把右手缓慢向后拉，同时用左手的弓对准靶心。',
                        '拉到合适距离后松开按键，箭就会射出。等这一箭结束，再拉下一箭。']),
              ('p','每轮 10 支箭。①距离可选近、中、远；切换距离会重新开始这一轮。②辅助瞄准可开关。③可改为右手持弓、左手拉弦。'),
              ('note','没有射出时，先检查拉弦手是否正确、是否先靠近搭箭位置，以及拉距是否足够。不要猛拉。拉弦时面板可能暂时不能点，先松开再操作。')]),
 dict(title='飞镖 按住拿镖 前挥时松开', intro='先看面板的“投掷手”。默认右手，切换到左手后请用左手操作。', image='darts',
      caption='① 目标距离  ② 投掷手  ③ 返回健康游戏  ④ 重新对准。截图中辅助瞄准为“关”。', maxh=285,
      blocks=[('steps',['用投掷手按住握持键或扳机键，虚拟飞镖会出现在手中。',
                        '保持按住，手臂朝镖盘平稳地向前挥动。',
                        '手还在向前移动时松开按键，飞镖就会飞出。',
                        '等命中或落地后，再按住按键拿下一镖。每轮共 10 镖。']),
              ('p','①切换距离会重开当前轮；“再来一轮”会重新开始。②切换投掷手。③回到健康游戏选择页。'),
              ('note','慢慢移动后松开，会被当作“放回飞镖”，不消耗次数。投不出去时不要猛甩手臂，适当增加平稳前挥速度，并在动作结束前松开。')]),
 dict(title='可选设备 连接两枚腕部传感器', intro='Motion Tracker 是戴在手腕上的可选追踪器。没有它们，可以直接握住左右手柄进行康复训练。', image='tracker',
      caption='① 已检测数量和当前模式  ② 重新配置传感器  ③ 开始左右匹配  ④ 开始腕部校准', maxh=275,
      blocks=[('steps',['在首页点击“设置”，进入“设备与传感器”。',
                        '准备两枚已开机、有电并佩戴稳固的追踪器。点击②“重新配置传感器”。',
                        '按系统弹窗选择两枚设备；操作见下一页。完成后返回应用。',
                        '查看①：检测到“2/2”表示两枚设备都被检测到；之后还要做左右匹配和校准。']),
              ('note','这张实机图显示“已检测 0/2”“当前模式：手柄”，表示截图时两枚追踪器尚未连接。不要把它当成连接成功的示例。'),
              ('p','“HMD”指头显。只想先体验时，点击“返回”，继续用手柄即可。不要为了连接追踪器反复清除已有匹配。')]),
 dict(title='选中设备 再做左右匹配与校准', intro='先完成系统设备选择，再回应用区分左右腕。一次只移动提示的那只手。', image='tracker-system',
      caption='① 系统提示“请选择 2 个追踪器”  ②“完成”。截图是选择过程，尚未完成连接。', maxh=265,
      blocks=[('steps',['按弹窗提示，短按每枚追踪器的电源键进行选择。选够两枚后，按系统提示点击“完成”。',
                        '返回应用并确认检测到“2/2”，点击“开始左右匹配”。',
                        '提示移动左腕时，只轻轻移动左腕，右腕保持不动；提示右腕时反过来做。',
                        '左右匹配成功后，点击“开始腕部校准”，双腕自然朝向正前方并短暂保持。',
                        '看到校准完成提示后，可用“快速佩戴测试”按提示检查左右是否戴反，再返回首页。']),
              ('note','匹配失败时重新按提示做“一只动，另一只不动”。“清除匹配”“高级诊断”“使用腕带中心”留给工作人员排查，第一次体验不必操作。')]),
 dict(title='结束体验 正常退出应用', intro='返回上一页不等于关闭应用。正常退出需要在首页再确认一次。', image='exit',
      caption='退出确认框：① 继续使用  ② 退出应用', maxh=260,
      blocks=[('steps',['先停止挥臂，站稳或坐稳。',
                        '乒乓球点击“退出返回”；射箭、飞镖点击“返回健康游戏”；康复训练点击“返回”或结果页的“返回选择”。',
                        '在选择页点击“返回上一页”，回到首页。',
                        '点击首页底部的“×”，看到这个确认框后，点击②“退出应用”。',
                        '若不想退出，点击①“继续使用”，会回到应用首页。']),
              ('sub','需要马上停止时'),
              ('p','先停止动作并保证身体稳定，再使用 PICO 系统键返回或呼出系统界面，由陪同人员协助结束应用。无需为了退出而完成整轮训练。')]),
 dict(title='卡住了 先按这里检查', intro='先停止手上的动作，再检查对应情况。不要连续快速点击或猛挥手柄。',
      blocks=[('sub','看不到射线 或按钮点不动'),
              ('p','确认手柄有电并已连接，轻按按键唤醒。让射线对准按钮，看到高亮再按一次扳机。灰色“待接入”入口不能进入。射箭、飞镖先松开手中动作再点面板。'),
              ('sub','康复视频黑屏 或倒计时不变化'),
              ('p','确认已经点训练页的“开始”，并等准备倒计时结束。片头渐亮、片尾渐黑属于正常过渡；若动作主体仍黑屏或时间一直不变，返回选择页重新进入，仍失败请工作人员检查版本。'),
              ('sub','总提示回到训练圈 或追踪丢失'),
              ('p','回到训练圈中心并保持稳定。确认双手柄仍连接且握在手里；用追踪器时检查是否 2/2、左右匹配和校准是否完成。暂时无法恢复可返回后用手柄重新体验。'),
              ('sub','球不发 箭不出 镖投不出去'),
              ('p','乒乓球检查是否已点“开始训练”或“继续训练”。射箭先靠近搭箭位置再按住向后拉。飞镖在平稳前挥尚未结束时松开，太慢会被当成放回。'),
              ('sub','面板方向不合适 或看不到真实环境'),
              ('p','射箭、飞镖和康复可面向安全方向点击“重新对准”；乒乓球先退出再进入。真实环境异常时先退出，请工作人员检查设备支持和应用权限。'),
              ('note','任何时候出现不适，先照顾体验者并停止体验，不要为了排查或提高分数继续动作。')]),
 dict(title='陪同人员 使用前后检查', intro='第一次使用时，由陪同人员读步骤，体验者每次只做一个操作。确认看到正确页面后，再继续下一步。',
      blocks=[('sub','开始前逐项确认'),
              ('checks',['周围伸臂、挥臂范围没有障碍物，安全边界已设置。',
                         '座椅稳定；使用轮椅时刹车已锁好。',
                         '头显文字清晰，双手柄有电、已连接，腕带收紧。',
                         '体验者会用“射线对准 + 轻按扳机”点击，也知道不舒服就停止。',
                         '使用追踪器时，检测到 2/2，并已完成左右匹配与腕部校准。']),
              ('sub','体验中留意'),
              ('checks',['提醒轻缓动作，不追球，不倚靠虚拟球桌。',
                         '操作返回和重新对准前，先停下挥臂。',
                         '画面加载时等待片刻，避免反复点击。']),
              ('sub','结束后逐项确认'),
              ('checks',['体验者已停止动作并站稳或坐稳，再协助摘下头显。',
                         '应用已退出，设备与手柄放回稳妥位置。']),
              ('note',f'本版图片均来自 PICO 实机，仅裁取操作区域并添加编号；按键识别页使用明确标注的示意图。手册日期 {DATE}。设备截图文件中的日期以设备时钟为准。')]),
]


PAGES += [
 dict(title='移动视频窗口和乒乓球面板', intro='轻按扳机是点击；按住扳机再移动是拖动。先停下训练动作，再调整位置。',
      pair=['video-drag','pingpong-drag'], pair_caption='① 对准视频画面拖动  ② 对准乒乓球完整面板顶部标题区域拖动',
      blocks=[('sub','视频窗口'),
              ('steps',['用手柄射线对准①视频画面，按住食指的扳机键不放。',
                        '缓慢移动手柄或改变射线指向，把窗口移到容易观看的位置，然后松开扳机固定。']),
              ('sub','乒乓球训练面板'),
              ('steps',['先暂停发球。若只看到小面板，点击“…”展开完整面板。',
                        '射线对准②顶部“乒乓球训练”标题附近的区域，按住扳机，缓慢移到合适位置后松开。']),
              ('note','拖动本身不会暂停训练或停止发球。面板主要作水平方向调整，高度可能保持不变；不必继续抬高手臂硬拖。拖不动时确认没有对准“开始训练”等功能按钮。'),
              ('p','视频位置乱了，可用康复面板的“重新对准”。乒乓球面板可退出到健康游戏选择页，面向安全方向后重新进入。完整位置说明见后两页。')]),
 dict(title='还有哪些窗口可以移动', intro='按当前场景配置和实机可见界面区分。看到拖动条时拖动条，看到功能按钮时按其功能操作。',
      image='rehab-select-drag', caption='③ 康复选择页顶部青色拖动条。它不是“开始训练”按钮。', maxh=175,
      blocks=[('table',(['窗口','移动方式'],[
          ['康复视频窗口','对准视频画面，按住扳机拖动，松开固定。'],
          ['乒乓球训练面板','完整面板顶部标题区可拖。小面板先点“…”展开，再拖。'],
          ['康复项目选择页','对准顶部青色拖动条，按住扳机移动；它移动的是选择界面。'],
          ['康复训练提示与结果页','未设置独立拖动手势。训练提示界面使用“重新对准”；结果页进入时自动放到前方。'],
          ['首页、传感器设置和退出确认框','没有独立的拖动操作。先返回首页或重新打开应用调整观看方向。'],
          ['健康游戏选择页','当前实机图没有显示独立拖动条。正常使用卡片；位置不合适可返回首页再进入。'],
          ['射箭、飞镖面板','不使用直接拖动，点击各自的“重新对准”，与靶位或镖盘一起重新摆放。'],
          ['地面训练圈与虚拟球桌','当前不作为直接拖动对象。训练圈用康复“重新对准”；球桌通过退出后重新进入自动摆放。'],
      ])),('note','拖动区与可点击按钮不是同一处。先对准规定区域再按住，不要抓住真实显示器或真实桌椅来移动虚拟面板。')]),
 dict(title='位置复位与数据重置分别做什么', intro='先面向安全、空旷且希望画面出现的方向，再点击对应按钮。复位不会代替暂停操作。',
      blocks=[('table',(['入口或按钮','作用与使用方法'],[
          ['康复“重新对准”','重新摆放训练圈、视频、训练功能面板及教练。站稳或坐稳，面向空旷方向后点击。它不是重新开始本次训练。'],
          ['射箭“重新对准”','把箭道、靶位和信息面板重新摆到当前朝向。先松开弓弦再点；此操作本身不清零本轮分数。'],
          ['飞镖“重新对准”','把镖盘和信息面板重新摆到当前朝向。先结束投掷动作再点；此操作本身不清零本轮分数。'],
          ['乒乓球“退出返回”后重新进入','回到健康游戏选择页，面向希望球桌出现的方向再进入。退出会结束当前训练并清空本次统计。'],
          ['乒乓球“重置数据”或“重”','只清空本次显示的命中、发球、漏接等统计，不用于恢复面板或球桌位置。'],
          ['射箭、飞镖“再来一轮”','开始新的 10 次一轮并清零当前轮，不等同于“重新对准”。'],
          ['首页或选择页位置不合适','首页可退出后面向前方重新打开；选择页可返回上一页再进入。当前没有可点的独立“位置复位”按钮。'],
          ['传感器“清除匹配”','清除左右腕对应关系，之后需重新匹配与校准。它不会移动任何面板，也不是普通的位置复位。'],
      ])),('note','已经拖好的窗口，进入另一个页面或点击“重新对准”后，可能按新的观看方向重新摆放。不要把拖动位置当成永久保存的设置。')]),
 dict(title='首页与选择页 所有入口说明', intro='首页用于选择模块；选择页用于进入具体项目。灰色、待接入入口不代表点击失败。',
      blocks=[('table',(['界面元素','作用'],[
          ['健康运动 / 开始体验','进入乒乓球、射箭、飞镖三项选择。游戏中的返回按钮称它为“健康游戏”。'],
          ['康复运动 / 开始训练','进入八段锦和太极选择；选好后，训练页还需再点“开始”。'],
          ['设置','打开“设备与传感器”，连接、左右匹配和校准腕部追踪器。'],
          ['VR 旅游、往日时光','当前未开放，不会进入新的体验。'],
          ['我的健康、排行榜','当前未开放；不能通过这些入口查看本机训练记录或排名。'],
          ['底部“−”','当前没有开放最小化功能；它不是面板复位或暂停按钮。'],
          ['底部“×”','弹出退出确认框。确认框的“继续使用”取消退出，“退出应用”关闭应用。'],
          ['今日推荐、约几分钟、强度','卡片说明，帮助辨认项目和估计体验安排；不是额外按钮，也不是强制训练时长。'],
          ['卡片图标与高亮效果','图标帮助认项目；高亮表示射线已对准，随后仍要轻按一次扳机。'],
          ['姓名、天气与时间','当前首页的示例显示内容，不代表已经读取用户档案或实时天气。'],
          ['选择页“返回上一页”','返回首页，不直接关闭应用。'],
      ]))]),
 dict(title='康复面板 每个显示区域的作用', intro='主要跟随动作示范，面板用于看阶段、时间和提示。得分不是必须完成的任务。',
      blocks=[('table',(['显示或按钮','怎样理解'],[
          ['动作名称与步骤提示','告诉你当前跟练哪一段、接下来做什么。同一段可包含展开与回收等多个步骤。'],
          ['视频窗口','八段锦动作示范，可直接拖动。片头渐亮、片尾渐黑提示准备和调息。'],
          ['倒计时或剩余时间','当前阶段剩余时间。准备、动作、调息时含义不同；暂停时应停止推进。'],
          ['完成度与进度环','当前动作达到观察目标的程度；不是全身医学评分，也不是整套训练剩余比例。'],
          ['绿色或黄色提示条','给出开始、保持、达标、准备、调息或暂停等下一步提示。'],
          ['动作 X/11 或 X/6','当前动作序号 / 本次动作总数。八段锦 11 段，太极 6 项。'],
          ['步骤、保持与距中心','步骤是当前动作内部进度；保持是被识别的保持时间；距中心是头部相对训练圈中心的位置距离。'],
          ['地面训练圈','标记本次训练区域。头部离开中心约 1.2 米会暂停，回到约 1.1 米内并追踪稳定后恢复。'],
          ['开始、返回、重新对准','分别是启动本次准备流程、取消当前训练返回选择、重新摆放训练环境。'],
          ['训练结果 / 返回选择','所有动作结束后显示结果并保存到本机；返回选择可换项目。当前结果页主要显示保存提示。'],
      ])),('note','视频、提示与教练资源以项目当前配置为准。当前主场景绑定了八段锦视频，未绑定太极视频；太极的使用范围见第 30 页。')]),
 dict(title='乒乓球 所有按钮与状态', intro='完整面板用于设置和控制，小面板减少训练时的遮挡。',
      blocks=[('table',(['按钮或区域','作用'],[
          ['难度“−”与“＋”','切换适中、进阶、挑战。难度影响发球速度、旋转和训练节奏；当前值可能保留上次选择。'],
          ['开始训练','开始自动发球，并显示训练小面板。'],
          ['暂停训练','停止发球并清除场上球；暂停后可用“继续训练”恢复。暂停时界面可能展开。'],
          ['继续训练','恢复自动发球；无需重新捡球或发球。'],
          ['“…”展开','显示完整训练面板，不表示停止发球。'],
          ['“收”','缩成小面板，不表示暂停或结束。'],
          ['重置数据 / “重”','清空本次统计；不移动面板，也不代替暂停。'],
          ['退出返回 / 房屋图标','停止发球、清理场上球、清空本次统计，回到健康游戏选择页。'],
          ['顶部标题区域','完整面板的拖动区域。按住扳机移动，松开固定。'],
          ['等待开始 / 训练中 / 已暂停','说明当前是否在自动发球，便于判断该按开始还是继续。'],
      ])),('sub','左手抓球是可选互动'),
              ('p','左手柄靠近虚拟球时按住握持键可抓住，松开释放。正常接发球不需要抓球，漏接后也不需要去捡球。')]),
 dict(title='乒乓球 数据和场景物体说明', intro='统计用于了解本次接球表现。重置数据和退出训练会清空当前显示统计。',
      blocks=[('table',(['项目','表示什么'],[
          ['命中','系统记录的有效击球次数。'],
          ['发球','系统记录的发球次数。'],
          ['漏接','本次未接到的来球统计，不要求体验者捡球。'],
          ['命中率','命中与发球统计形成的比例，刚开始可能显示 0%。'],
          ['发球速度','当前难度使用的来球速度；m/s 表示米每秒。'],
          ['旋转速度','发球设置中的旋转强度；rad/s 表示每秒弧度。不是需要手动填写的数字。'],
          ['回球速度与旋转反馈','某些显示状态用于反馈击球后的速度和旋转，未击球时可能没有新数据。'],
          ['球桌、球网与球拍','用于判断球的运动方向与击球位置；右手柄驱动球拍，都是虚拟物体。'],
          ['真实环境背景','帮助看清周围真实物品。看到真实环境仍需遵守场地边界，不依靠虚拟球桌站立。'],
      ])),('note','不需要追求高速或满分；优先保证平稳、舒适的挥拍动作。未接到球会自然进入下一次发球。')]),
 dict(title='射箭与飞镖 所有控制按钮', intro='两项进入后自动开始一轮，不需要另找“开始”按钮。先看当前持弓手或投掷手。',
      blocks=[('table',(['按钮','作用与影响'],[
          ['射箭 近距 / 中距 / 远距','目标约 4 / 6 / 8.5 米。更换距离会清零并重新开始当前轮。'],
          ['飞镖 近距 / 标准 / 远距','目标约 1.8 / 2.4 / 3 米。更换距离会清零并重新开始当前轮。'],
          ['辅助瞄准 开/关','开启后对接近靶心或盘心的方向作有限辅助，不是自动必中。射箭开启时会显示轨迹预览。'],
          ['持弓手 左手/右手','指定哪只手持弓；另一只手负责搭弦。松开拉弦后再切换。'],
          ['投掷手 右手/左手','指定哪只手拿镖、前挥和松开。切换后用新的投掷手操作。'],
          ['重新对准','按当前朝向重新放置靶位或镖盘及面板。本身不清零当前轮。'],
          ['再来一轮','重开 10 箭或 10 镖，清零当前轮分数和次数。'],
          ['返回健康游戏','离开当前项目，回到乒乓球、射箭和飞镖选择页。'],
      ])),('note','持弓手、投掷手和辅助瞄准状态会保存。截图中的开关状态只是当时的选择，进入应用后请查看按钮实际文字。')]),
 dict(title='射箭与飞镖 分数和反馈说明', intro='看剩余次数即可判断这一轮还剩多少。慢放回飞镖与完成一次投掷不同。',
      blocks=[('table',(['显示或效果','作用'],[
          ['总分','当前轮的累积分数。'],
          ['剩余箭数 / 剩余镖数','剩余次数 / 本轮总数，例如 9/10 表示还剩 9 次，不是已经用掉 9 次。'],
          ['上一箭 / 上一镖','最近一次结果，可能显示环数、分值、脱靶或尚无结果。'],
          ['历史最佳','设备本机保存的该距离档位最佳成绩，不是联网排行榜。'],
          ['目标距离与高亮档位','当前使用的距离。高亮帮助看清已选中哪一档。'],
          ['靶位 / 镖盘','虚拟瞄准目标。移动方向可用“重新对准”调整。'],
          ['虚拟弓弦 / 手中飞镖','按住抓取键后跟随手柄动作；松开才触发释放判定。'],
          ['状态文字、星级和鼓励语','提示搭弦、前挥、剩余次数及本轮完成情况。完成 10 次后可再来一轮或返回。'],
          ['操作时暂时点不动面板','深度拉弓和高速挥镖时会临时阻止 UI 误触。先松开或结束动作再点击。'],
      ])),('note','射箭拉距不足时不会发射。飞镖速度太低时会被当作放回，不消耗一镖。不要为了触发发射而猛拉或猛甩。')]),
 dict(title='传感器设置 每个按钮的作用', intro='先连接，再匹配左右，最后校准。后面几项主要供现场工作人员排查。',
      blocks=[('table',(['按钮','作用与使用时机'],[
          ['重新配置传感器','打开 PICO 系统设备选择页。设备没连上或需要重新选择时使用。'],
          ['开始左右匹配','通过先移动左腕、再移动右腕，确定两枚追踪器与左右手的对应关系。'],
          ['开始腕部校准','在匹配成功后记录安装方向，减少佩戴方向造成的位置或姿态偏差。'],
          ['快速佩戴测试','按提示移动或抬起左腕，检查是否把左右追踪器戴反。'],
          ['清除匹配','删除已保存的左右对应关系，之后重新匹配和校准。不是普通的刷新按钮。'],
          ['开始/停止传感器测试','开启或关闭位置测试标记，用来检查追踪器的空间位置。'],
          ['高级诊断 / 关闭高级诊断','展开或收起更详细的设备、Pose 与绑定状态，供工作人员排查。'],
          ['使用腕带中心','使用传感器中心作为腕部中心，跳过方向偏移校准。仅在工作人员指导下使用。'],
          ['返回','关闭设置页，回到首页。不会因此卸载或关闭追踪器。'],
          ['系统弹窗 完成 / ×','选够两枚后按“完成”确认；“×”关闭系统选择窗口。关闭时尚未选择成功，就需重新配置。'],
      ])),('note','不使用追踪器时，直接返回并使用手柄。乒乓球、射箭和飞镖仍需要手柄，追踪器不能替代它们的点击、球拍和抓取按键。')]),
 dict(title='传感器状态 怎样判断是否正常', intro='检测到两枚设备，只代表连接数量满足要求；还要检查左右匹配、校准和信号状态。',
      blocks=[('table',(['状态区域','怎样理解与处理'],[
          ['已检测 0/2、1/2、2/2','分别表示检测到零枚、一枚、两枚追踪器。少于两枚先检查开机、电量与系统连接。'],
          ['HMD 正常 / 追踪丢失','HMD 指头显。丢失时保持环境照明与身体稳定，等待追踪恢复。'],
          ['当前模式 手柄 / 腕部追踪','说明当前康复输入来源。追踪器不可用时会回退手柄，不表示所有游戏都改用追踪器。'],
          ['左腕 / 右腕卡片','分别显示对应关系、连接与信号状态。未绑定时按提示开始左右匹配。'],
          ['ID','追踪器的设备标识，供核对左右设备。它不是要用户输入的号码。'],
          ['稳定帧','连续稳定采样数量，供排查信号；不是本次动作得分。'],
          ['Pose 正常 / 信号暂时丢失','Pose 指设备位置和方向。信号丢失时先保持稳定，必要时重新检查连接。'],
          ['正在识别 / 上次已识别未保存','按提示完成另一只腕的识别；两侧完整成功前不要当作已经保存。'],
          ['校准完成与快速佩戴测试结果','用于确认安装方向和左右手；出现失败提示时按提示重做，不要同时移动双腕。'],
      ])),('note','本机保存的左右匹配与校准可用于后续体验。更换设备、调换左右或改变佩戴方式后，要重新检查，不能只看“2/2”。')]),
 dict(title='当前八段锦 11 段练习顺序', intro='每一段作为一个训练片段记录结果。同一段内部会检查原有动作步骤，不再拆成短视频反复切换。',
      blocks=[('table',(['顺序与名称','视频与观察内容'],[
          ['1 无极桩与抱球预备','自然站姿或坐姿放松，再形成舒适抱球姿势。'],
          ['2 两手托天理三焦','保留前两遍，观察双腕抬起、停留和回收的过程。'],
          ['3 右开弓与并步回收','右侧展开与回收放在同一段。'],
          ['4 左开弓与并步回收','左侧展开与回收放在同一段。'],
          ['5 右上举与下落','右腕上举及回落。'],
          ['6 左上举与下落','左腕上举及回落。'],
          ['7 右后瞧与转正','向右后瞧及回到正前方。'],
          ['8 左后瞧与转正','向左后瞧及回到正前方。'],
          ['9 左右出拳收拳','左右各两遍，每次出拳包含收回。'],
          ['10 提踵','视频两遍。当前主要观察上身稳定，不通过头部高度冒充脚部测量。'],
          ['11 抱腹与收势调息','双手抱腹，完成舒展后的收势与自然呼吸。'],
      ])),('note','本版是按当前需求选取的适老练习流程，已移除摇头摆尾和攀足片段。以舒适幅度为准，不按视频人物的幅度强行抬高、扭转或下探。')]),
 dict(title='太极入口 当前可用内容与边界', intro='当前太极入口接入了六项文字引导与动作观察。主康复场景尚未绑定太极视频，不要把没有太极视频当作已经加载的视频故障。',
      blocks=[('table',(['项目','当前提示内容'],[
          ['起势','双手同步缓慢抬起，再缓慢下落。'],
          ['云手','双手在身体前方左右移动，文字步骤包含三个温和周期。'],
          ['野马分鬃','一手前推、另一手后分，左右切换。'],
          ['白鹤亮翅','一手在上、一手在下，舒适稳定保持。'],
          ['搂膝拗步','一手下搂、一手前推，左右切换；当前不判断步法。'],
          ['收势','双手缓慢下落并放松。'],
      ])),('sub','怎样使用'),
              ('p','在康复选择页点击“太极”的“开始训练”，再按训练页“开始”，跟随动作名称和文字提示完成可观察的手部与上身动作。没有可用视频时按普通动作计时推进。'),
              ('note','虚拟教练只有绑定了对应动画才会播放；出现“暂无教练动画”或相关提示时，不代表有完整示范。此时以文字提示为主，不把占位提示当作正在演示。'),
              ('note','卡片上的约 12 分钟是界面估计值，不是当前流程的强制时长。训练计时、暂停、返回与结果页的使用方式与康复通用流程相同。')]),
]


class Manual:
    def __init__(self):
        PDF.parent.mkdir(parents=True, exist_ok=True)
        self.c = canvas.Canvas(str(PDF), pagesize=A4, pageCompression=1)
        self.c.setTitle('PICO 康养应用图文使用手册')
        self.c.setAuthor('PicoElderCareVR 项目')
        self.w, self.h = A4; self.x=45; self.width=self.w-90
        self.style = ParagraphStyle('body', fontName='YaHei', fontSize=12.7, leading=20.3,
                                    wordWrap='CJK', textColor=black, spaceAfter=8)

    def para(self, text, font=None, size=None, color=None, left=0, gap=9):
        style = ParagraphStyle('p', parent=self.style, fontName=font or self.style.fontName,
                               fontSize=size or self.style.fontSize, textColor=color or black,
                               leading=(size*1.55 if size else self.style.leading))
        safe=html.escape(text).replace('\n','<br/>')
        p=Paragraph(safe,style); _,height=p.wrap(self.width-left, self.h)
        assert self.y-height>49, f'Page {self.page} overflows: {text[:45]}, y={self.y}, h={height}'
        p.drawOn(self.c,self.x+left,self.y-height);self.y-=height+gap

    def image(self, name, caption, maxh):
        path=FIG/(name+'.png');im=Image.open(path)
        w=min(self.width,maxh*im.width/im.height);h=w*im.height/im.width
        self.c.drawImage(str(path),self.x+(self.width-w)/2,self.y-h,width=w,height=h)
        self.y-=h+7
        self.para(caption,size=10.1,color=GRAY,gap=11)

    def table(self, data):
        headings,rows=data
        style=ParagraphStyle('cell',parent=self.style,fontSize=11.2,leading=17)
        widths=[self.width*.29,self.width*.71]
        cells=[[Paragraph(html.escape(t),style) for t in headings]]
        cells.extend([[Paragraph(html.escape(t),style) for t in row] for row in rows])
        table=Table(cells,colWidths=widths,hAlign='LEFT')
        table.setStyle(TableStyle([
            ('BACKGROUND',(0,0),(-1,0),LIGHT),('GRID',(0,0),(-1,-1),.5,HexColor('#D9D9D9')),
            ('VALIGN',(0,0),(-1,-1),'MIDDLE'),('LEFTPADDING',(0,0),(-1,-1),9),
            ('RIGHTPADDING',(0,0),(-1,-1),9),('TOPPADDING',(0,0),(-1,-1),8),
            ('BOTTOMPADDING',(0,0),(-1,-1),8)]))
        _,h=table.wrap(self.width,self.h)
        assert self.y-h>49,f'Table overflow on page {self.page}: {h}, y={self.y}'
        table.drawOn(self.c,self.x,self.y-h);self.y-=h+15

    def pair(self,names,caption):
        images=[Image.open(FIG/(name+'.png')) for name in names]
        cell=(self.width-14)/2
        heights=[min(220,cell*im.height/im.width) for im in images]
        for i,(name,im,h) in enumerate(zip(names,images,heights)):
            w=h*im.width/im.height
            self.c.drawImage(str(FIG/(name+'.png')),self.x+i*(cell+14)+(cell-w)/2,self.y-h,width=w,height=h)
        self.y-=max(heights)+7;self.para(caption,size=10.1,color=GRAY,gap=11)

    def render(self):
        for i,page in enumerate(PAGES,1):
            self.page=i;self.y=self.h-49
            self.c.bookmarkPage('p'+str(i));self.c.addOutlineEntry(page['title'],'p'+str(i),level=0)
            self.c.setFont('YaHei',9);self.c.setFillColor(GRAY)
            self.c.drawString(self.x,self.h-25,'PicoElderCareVR  图文使用手册')
            if i>1:
                self.c.drawRightString(self.w-45,self.h-25,'返回目录')
                self.c.linkRect('', 'p1', (self.w-110,self.h-32,self.w-43,self.h-15), relative=0)
            self.para(page['title'],font='YaHeiBold',size=22.5,gap=13)
            self.para(page['intro'],size=12.7,color=GRAY,gap=13)
            if page.get('image'):self.image(page['image'],page['caption'],page.get('maxh',260))
            if page.get('image2'):self.image(page['image2'],page['caption2'],page.get('maxh2',150))
            if page.get('pair'):self.pair(page['pair'],page['pair_caption'])
            for kind,text in page['blocks']:
                if kind=='table':self.table(text)
                elif kind=='sub':self.para(text,font='YaHeiBold',size=14.5,gap=6)
                elif kind in ('steps','checks'):
                    for n,item in enumerate(text,1):
                        y=self.y
                        if kind=='steps':
                            self.c.setFillColor(TEAL);self.c.circle(self.x+9,y-10,9,fill=1,stroke=0)
                            self.c.setFillColor(white);self.c.setFont('YaHeiBold',11)
                            self.c.drawCentredString(self.x+9,y-14,str(n))
                        else:
                            self.c.setStrokeColor(TEAL);self.c.setLineWidth(1.1);self.c.rect(self.x+2,y-16,12,12)
                        self.para(item,left=28,gap=8)
                elif kind=='nav':self.para(text,size=10.6,color=GRAY,gap=6)
                elif kind=='note':self.para(text,size=11.4,color=GRAY,gap=10)
                else:self.para(text)
            self.c.setStrokeColor(HexColor('#D8E0E1'));self.c.line(45,40,self.w-45,40)
            self.c.setFont('YaHei',9);self.c.setFillColor(GRAY)
            self.c.drawString(45,25,DATE+'  实机图文版')
            self.c.drawRightString(self.w-45,25,f'{i} / {len(PAGES)}')
            self.c.showPage()
        self.c.save()


def html_manual():
    parts=['<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>PICO 康养应用图文使用手册</title>',
           '''<style>body{font-family:"Microsoft YaHei",sans-serif;color:#142126;background:#eef3f3;margin:0;line-height:1.8}main{max-width:900px;margin:auto}header,section{background:white;padding:32px 40px;margin:20px 0;border-radius:8px}h1{font-size:30px}h2{font-size:25px}h3{font-size:20px;margin-bottom:8px}p,li{font-size:18px}li{margin:12px 0}a{color:#176b70}img{display:block;max-width:100%;max-height:470px;object-fit:contain;margin:auto}figure{margin:24px 0}figcaption,.note{font-size:15px;color:#536168}nav{display:flex;flex-wrap:wrap;gap:8px 18px}nav a{font-size:16px}.back{font-size:14px}@media(max-width:600px){header,section{padding:20px 18px;margin:12px 0}p,li{font-size:17px}}@media print{body{background:white}header{display:none}section{break-before:page;border-radius:0;margin:0;padding:0}.back{display:none}p,li{font-size:12pt}img{max-height:270px}}</style><main><header id="top"><h1>PICO 康养应用图文使用手册</h1><p>看图找按钮，按步骤操作。图片来自 PICO 实机。</p><nav>''']
    for i,p in enumerate(PAGES,1):parts.append(f'<a href="#p{i}">{i} {html.escape(p["title"])}</a>')
    parts.append('</nav></header>')
    for i,p in enumerate(PAGES,1):
        parts.append(f'<section id="p{i}"><a class="back" href="#top">返回目录</a><h2>{i} {html.escape(p["title"])}</h2><p>{html.escape(p["intro"])}</p>')
        for suffix in ('','2'):
            if p.get('image'+suffix):parts.append(f'<figure><img src="images/{p["image"+suffix]}.png" alt="{html.escape(p["caption"+suffix])}"><figcaption>{html.escape(p["caption"+suffix])}</figcaption></figure>')
        if p.get('pair'):
            parts.append('<figure style="display:flex;flex-wrap:wrap;gap:10px">'+''.join(
                f'<img style="max-width:48%" src="images/{name}.png" alt="{html.escape(p["pair_caption"])}">' for name in p['pair'])+
                '<figcaption style="width:100%">'+html.escape(p['pair_caption'])+'</figcaption></figure>')
        for kind,text in p['blocks']:
            if kind=='table':
                heads,rows=text
                parts.append('<table style="width:100%;border-collapse:collapse;font-size:17px"><thead><tr>'+''.join(
                    '<th style="background:#e9f1f1;border:1px solid #d9d9d9;padding:12px;text-align:left">'+html.escape(t)+'</th>' for t in heads)+'</tr></thead><tbody>')
                for row in rows:parts.append('<tr>'+''.join('<td style="border:1px solid #d9d9d9;padding:12px">'+html.escape(t)+'</td>' for t in row)+'</tr>')
                parts.append('</tbody></table>')
            elif kind in ('steps','checks'):
                tag='ol' if kind=='steps' else 'ul'
                parts.append('<'+tag+'>'+''.join('<li>'+html.escape(t)+'</li>' for t in text)+'</'+tag+'>')
            elif kind=='sub':parts.append('<h3>'+html.escape(text)+'</h3>')
            else:parts.append('<p'+(' class="note"' if kind in ('note','nav') else '')+'>'+html.escape(text).replace('\n','<br>')+'</p>')
        parts.append('</section>')
    parts.append('</main></html>');(DOC/'index.html').write_text('\n'.join(parts),encoding='utf-8')


def markdown_reference():
    parts=['# 全部功能与窗口操作对照\n\n本页对应图文手册第 18-30 页，逐项说明拖动、复位、入口、按钮、显示数据与当前训练内容。\n']
    for i,p in enumerate(PAGES[17:],18):
        parts.extend([f'\n## {i} {p["title"]}\n',p['intro']+'\n'])
        if p.get('image'):parts.append(f'\n![{p["caption"]}](images/{p["image"]}.png)\n\n{p["caption"]}\n')
        for name in p.get('pair',[]):parts.append(f'\n![拖动区域](images/{name}.png)\n')
        for kind,text in p['blocks']:
            if kind=='table':
                headings,rows=text;parts.append('\n| '+' | '.join(headings)+' |\n| '+' | '.join(['---']*len(headings))+' |\n')
                parts.extend('| '+' | '.join(t.replace('|','/') for t in row)+' |\n' for row in rows)
            elif kind in ('steps','checks'):
                parts.append('\n');parts.extend((f'{n}. ' if kind=='steps' else '- [ ] ')+t+'\n' for n,t in enumerate(text,1))
            elif kind=='sub':parts.append('\n### '+text+'\n')
            else:parts.append('\n'+text+'\n')
    (DOC/'功能与窗口对照.md').write_text(''.join(parts),encoding='utf-8')


def update_detailed_guide():
    p=ROOT/'USER_GUIDE.md';s=p.read_text(encoding='utf-8-sig')
    s=re.sub(r'<!-- ILLUSTRATED_GUIDE_START -->.*?<!-- ILLUSTRATED_GUIDE_END -->\n*','',s,flags=re.S)
    s=re.sub(r'\n<!-- MANUAL_FIGURE .*?<!-- END_MANUAL_FIGURE -->\n','\n',s,flags=re.S)
    s=re.sub(r'<!-- DRAG_GUIDE_START -->.*?<!-- DRAG_GUIDE_END -->\n*','',s,flags=re.S)
    header='''<!-- ILLUSTRATED_GUIDE_START -->
图文版入口：[可打印 PDF](output/pdf/PICO康养应用图文使用手册.pdf) · [离线网页版](Documentation/UserManual/index.html) · [全部功能与窗口操作对照](Documentation/UserManual/功能与窗口对照.md)

第一次使用建议先读图文版第 1-4 页。界面图片均来自 PICO 实机；编号对应点击位置。
按键识别图为示意图。截图中的姓名、时间、分数和传感器连接数量是当时的状态，不代表默认值。

快速开始：清理场地并套好腕带 → 打开 `PicoElderCareVR` → 射线对准按钮后轻按扳机 →
选“康复运动”或“健康运动” → 训练结束返回首页 → 点“×”并确认“退出应用”。
<!-- ILLUSTRATED_GUIDE_END -->

'''
    first=s.index('\n')+1;s=s[:first]+'\n'+header+s[first:].lstrip('\n')
    drag='''<!-- DRAG_GUIDE_START -->
### 4.1 拖动窗口与恢复位置

- **康复视频窗口**：射线对准视频画面，按住扳机键，缓慢移动手柄或改变射线指向，松开后固定。
- **乒乓球训练面板**：小面板先点“…”展开，射线对准完整面板顶部标题区域，按住扳机拖动，松开固定。先暂停发球再调位置。
- **康复项目选择页**：有青色拖动条时，对准该条按住扳机拖动。不要对准“开始训练”等功能按钮来拖。
- **恢复位置**：康复用“重新对准”重摆训练圈、视频、功能面板与教练；射箭、飞镖用各自的“重新对准”重摆靶位或镖盘及面板；乒乓球退出到选择页再面向空旷方向重新进入。
- 拖动本身不暂停训练，也不停止发球。面板高度可能保持不变。**“重置数据”只清空统计，不恢复位置**。

所有窗口的拖动边界、复位和按钮作用见 [全部功能与窗口操作对照](Documentation/UserManual/功能与窗口对照.md)。
<!-- DRAG_GUIDE_END -->

'''
    s=s.replace('## 5. 首页功能\n',drag+'## 5. 首页功能\n',1)
    s=s.replace('以及“健康游戏”“康复运动”等功能卡片','以及“健康运动”“康复运动”等功能卡片')
    s=s.replace('正常情况下会看到“VR 康养服务”首页，以及“健康运动”“康复运动”等功能卡片。','正常情况下会看到包含“健康运动”“康复运动”和“设置”的首页。')
    s=s.replace('- **健康游戏**：进入乒乓球、射箭和飞镖选择页。','- **健康运动**：进入乒乓球、射箭和飞镖选择页（游戏内返回按钮使用“健康游戏”名称）。')
    s=s.replace('在首页点击“健康游戏”，','在首页点击“健康运动”，')
    boundary='当前主康复场景绑定了八段锦视频，尚未绑定太极示范视频。太极以动作名称、文字提示和普通动作计时引导；教练动画依对应资源配置显示。详见图文版第 30 页。'
    if boundary not in s:
        s=s.replace('## 8. 康复运动\n','## 8. 康复运动\n\n'+boundary+'\n',1)
    insertions={
        '## 1. 先记住三个操作':['controller'],
        '## 5. 首页功能':['home'],
        '### 6.1 连接设备':['tracker','tracker-system'],
        '## 7. 健康游戏':['games'],
        '### 7.1 乒乓球':['pingpong-ready','pingpong-overview','pingpong-compact'],
        '### 7.2 射箭':['archery'],
        '### 7.3 飞镖':['darts'],
        '### 8.1 选择并准备':['rehab-select','rehab-ready'],
        '### 8.2 跟随训练':['rehab-playing'],
        '### 8.4 完成训练':['rehab-result'],
        '## 9. 正常关闭应用':['exit'],
    }
    for heading,names in insertions.items():
        figures='\n<!-- MANUAL_FIGURE '+names[0]+' -->\n'
        for name in names:
            caption=next((p['caption'] for p in PAGES if p.get('image')==name),None)
            if caption is None:caption=next((p['caption2'] for p in PAGES if p.get('image2')==name),name)
            figures+=f'\n![{caption}](Documentation/UserManual/images/{name}.png)\n\n{caption}\n'
        figures+='<!-- END_MANUAL_FIGURE -->\n'
        assert heading in s,heading;s=s.replace(heading+'\n',heading+'\n'+figures,1)
    p.write_text(s,encoding='utf-8',newline='\n')


def main():
    FIG.mkdir(parents=True,exist_ok=True);QA.mkdir(parents=True,exist_ok=True);fonts()
    manifest={name:figure(name,spec) for name,spec in FIGURES.items()}
    controller_figure();Manual().render();html_manual();markdown_reference();update_detailed_guide()
    (DOC/'source_manifest.json').write_text(json.dumps(dict(date=DATE,
        note='设备时钟与手册日期不同；用户确认的实机素材。源文件保持原样存于 outputs/user-manual-sources。',
        figures=manifest),ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    doc=fitz.open(PDF)
    assert len(doc)==len(PAGES)
    for n,page in enumerate(doc,1):
        assert PAGES[n-1]['title'] in page.get_text(),f'Title missing on page {n}'
        page.get_pixmap(matrix=fitz.Matrix(1.45,1.45),alpha=False).save(QA/f'page-{n:02}.png')
    print(f'Created {len(doc)}-page PDF, offline HTML, detailed Markdown illustrations and source manifest.')
    print(PDF)


if __name__=='__main__':main()
