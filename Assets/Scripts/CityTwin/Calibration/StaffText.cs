using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace CityTwin.Calibration
{
    public enum StaffLanguage { English, Chinese, Kazakh }

    /// <summary>
    /// The staff screens' language (setup menu, centre buttons, help): English, Chinese or Kazakh, remembered on this PC.
    /// The English text is the key, so a text without a translation simply shows in English. Only for staff: what
    /// visitors read comes from the client's approved texts in game_config.json and never from here.
    /// </summary>
    public static class StaffText
    {
        private const string PrefsKey = "CityTwin.StaffLanguage";

        public static readonly (StaffLanguage language, string label)[] Choices =
        {
            (StaffLanguage.English, "EN"), (StaffLanguage.Chinese, "中文"), (StaffLanguage.Kazakh, "ҚАЗ"),
        };

        private static StaffLanguage? _language;

        public static StaffLanguage Language
        {
            get => _language ??= (StaffLanguage)Mathf.Clamp(PlayerPrefs.GetInt(PrefsKey, 0), 0, 2);
            set
            {
                if (Language == value) return;
                _language = value;
                PlayerPrefs.SetInt(PrefsKey, (int)value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>This text in the staff language.</summary>
        public static string T(string english) => Translate(english, Language);

        /// <summary>A text with values in it: "{0} POINTS".</summary>
        public static string F(string english, params object[] values) =>
            string.Format(CultureInfo.InvariantCulture, T(english), values);

        public static string Translate(string english, StaffLanguage language)
        {
            if (string.IsNullOrEmpty(english) || language == StaffLanguage.English || !Table.TryGetValue(english, out var t)) return english;
            return language == StaffLanguage.Chinese ? t.zh : t.kk;
        }

        /// <summary>English -> Chinese, Kazakh.</summary>
        public static IReadOnlyDictionary<string, (string zh, string kk)> Entries => Table;

        private static readonly Dictionary<string, (string zh, string kk)> Table = new Dictionary<string, (string, string)>
        {
            // ---------- modes ----------
            ["Test game: one play area"] = ("测试游戏：一个游戏区", "Сынақ ойыны: бір ойын алаңы"),
            ["4 games, test rig (2 screens)"] = ("4 个游戏：测试台（2 个屏幕）", "4 ойын: сынақ стенді (2 экран)"),
            ["4 games: Resolume (Spout)"] = ("4 个游戏：Resolume（Spout）", "4 ойын: Resolume (Spout)"),
            ["Video out: second monitor"] = ("视频输出：第二台显示器", "Бейне шығысы: екінші монитор"),

            // ---------- header, tabs, footer ----------
            ["CALIBRATION"] = ("校准", "КАЛИБРЛЕУ"),
            ["UNSAVED"] = ("未保存", "САҚТАЛМАҒАН"),
            ["SAVED"] = ("已保存", "САҚТАЛҒАН"),
            ["HIDE"] = ("隐藏", "ЖАСЫРУ"),
            ["MENU"] = ("菜单", "МӘЗІР"),
            ["PROJECTOR"] = ("投影仪", "ПРОЕКТОР"),
            ["CAMERA"] = ("摄像头", "КАМЕРА"),
            ["SETUP"] = ("设置", "БАПТАУ"),
            ["HELP"] = ("帮助", "КӨМЕК"),
            ["CANCEL"] = ("取消", "БАС ТАРТУ"),
            ["SAVE"] = ("保存", "САҚТАУ"),
            ["SAVE & CLOSE"] = ("保存并关闭", "САҚТАП, ЖАБУ"),
            ["CLOSE"] = ("关闭", "ЖАБУ"),

            // ---------- centre buttons ----------
            ["GAME CONFIG"] = ("游戏配置", "ОЙЫН КОНФИГІ"),
            ["CLOSE CONFIG"] = ("关闭配置", "КОНФИГТІ ЖАБУ"),
            ["SENSORS"] = ("传感器", "СЕНСОРЛАР"),
            ["QUIT"] = ("退出", "ШЫҒУ"),
            ["SURE? QUIT"] = ("确定退出？", "ШЫҒАСЫЗ БА?"),

            // ---------- projector tab ----------
            ["MESH"] = ("网格", "ТОР"),
            ["CORNERS"] = ("角点", "БҰРЫШТАР"),
            ["CLICK A NODE · DRAG OR ARROWS"] = ("点击节点 · 拖动或用方向键", "ТҮЙІНДІ БАСЫҢЫЗ · СҮЙРЕҢІЗ НЕ КӨРСЕТКІЛЕР"),
            ["CLICK AN INNER POINT · DRAG OR ARROWS"] = ("点击内侧的点 · 拖动或用方向键", "ІШКІ НҮКТЕНІ БАСЫҢЫЗ · СҮЙРЕҢІЗ НЕ КӨРСЕТКІЛЕР"),
            ["SHIFT ×10 · ALT FINE · SPACE NEXT POINT"] = ("SHIFT ×10 · ALT 微调 · 空格 下一点", "SHIFT ×10 · ALT ДӘЛ · БОС ОРЫН КЕЛЕСІ НҮКТЕ"),
            ["RESET POINT"] = ("重置此点", "НҮКТЕНІ ҚАЙТАРУ"),
            ["UNDO"] = ("撤销", "БОЛДЫРМАУ"),
            ["FLATTEN"] = ("拉平", "ТЕГІСТЕУ"),
            ["RESET THIS PROJECTOR"] = ("重置此投影仪", "ОСЫ ПРОЕКТОРДЫ ҚАЙТАРУ"),
            ["RESET PROJECTOR"] = ("重置投影仪", "ПРОЕКТОРДЫ ҚАЙТАРУ"),
            ["RESET ALL"] = ("全部重置", "БӘРІН ҚАЙТАРУ"),
            ["SEAM"] = ("接缝", "ЖІК"),
            ["SEAM CUT ON"] = ("接缝裁切：开", "ЖІК КЕСУ ҚОСУЛЫ"),
            ["SEAM CUT OFF"] = ("接缝裁切：关", "ЖІК КЕСУ ӨШІРУЛІ"),
            ["POSITION"] = ("位置", "ОРНЫ"),

            // ---------- camera tab ----------
            ["NO GAME RUNNING · NO CAMERA"] = ("没有运行中的游戏 · 没有摄像头", "ОЙЫН ЖОҚ · КАМЕРА ЖОҚ"),
            ["CAMERA {0}"] = ("摄像头 {0}", "КАМЕРА {0}"),
            ["CALIBRATED"] = ("已校准", "КАЛИБРЛЕНГЕН"),
            ["NOT CALIBRATED"] = ("未校准", "КАЛИБРЛЕНБЕГЕН"),
            ["{0} POINTS · ERROR {1:0.0} CM"] = ("{0} 个点 · 误差 {1:0.0} 厘米", "{0} НҮКТЕ · ҚАТЕ {1:0.0} СМ"),
            ["SAVE THE PROJECTOR FIRST"] = ("请先保存投影仪设置", "АЛДЫМЕН ПРОЕКТОРДЫ САҚТАҢЫЗ"),
            ["PROJECTOR MOVED SINCE THIS FIT"] = ("校准后投影仪被移动过", "КАЛИБРЛЕУДЕН КЕЙІН ПРОЕКТОР ЖЫЛЖЫҒАН"),
            ["STILL LINES UP"] = ("仍然对齐", "ӘЛІ ДӘЛ КЕЛЕДІ"),
            ["CALIBRATE"] = ("校准", "КАЛИБРЛЕУ"),
            ["CALIBRATE AGAIN"] = ("重新校准", "ҚАЙТА КАЛИБРЛЕУ"),
            ["CLEAR"] = ("清除", "ТАЗАЛАУ"),
            ["CLEAR THIS AREA"] = ("清空此区域", "ОСЫ АЛАҢДЫ БОСАТЫҢЫЗ"),
            ["BACK"] = ("返回", "АРТҚА"),
            ["NEXT"] = ("下一个", "КЕЛЕСІ"),
            ["SKIP"] = ("跳过", "ӨТКІЗУ"),
            ["RESTART"] = ("重新开始", "ҚАЙТА БАСТАУ"),
            ["PLAY AREA → SENSOR"] = ("游戏区 → 传感器", "ОЙЫН АЛАҢЫ → СЕНСОР"),
            ["AREA {0}"] = ("区域 {0}", "АЛАҢ {0}"),
            ["SENSOR {0}"] = ("传感器 {0}", "СЕНСОР {0}"),
            ["UNUSED"] = ("未使用", "БОС"),
            ["1 TILE"] = ("1 个方块", "1 ПЛИТКА"),
            ["{0} TILES"] = ("{0} 个方块", "{0} ПЛИТКА"),
            ["SENSOR {0} = PI {1} · PORT {2} · KEYS 1-4"] = ("传感器 {0} = PI {1} · 端口 {2} · 按键 1-4", "СЕНСОР {0} = PI {1} · ПОРТ {2} · 1-4 ПЕРНЕЛЕРІ"),
            ["PICK THE SENSOR FOR THIS AREA (KEYS 1-4)"] = ("为此区域选择传感器（按键 1-4）", "ОСЫ АЛАҢНЫҢ СЕНСОРЫН ТАҢДАҢЫЗ (1-4)"),

            // ---------- sensors (Pis) ----------
            ["SENSORS (RASPBERRY PI)"] = ("传感器（树莓派）", "СЕНСОРЛАР (RASPBERRY PI)"),
            ["NO GAME ON THIS SENSOR"] = ("此传感器没有对应的游戏", "БҰЛ СЕНСОРДА ОЙЫН ЖОҚ"),
            ["{0} · {1:0} MSG/S"] = ("{0} · {1:0} 条/秒", "{0} · {1:0} ХАБ/С"),
            ["RESTART TRACKER"] = ("重启识别", "ТРЕКЕРДІ ҚАЙТА ҚОСУ"),
            ["REBOOT PI"] = ("重启 PI", "PI-ДІ ҚАЙТА ЖҮКТЕУ"),
            ["SURE? REBOOT"] = ("确定重启？", "ҚАЙТА ЖҮКТЕУ КЕРЕК ПЕ?"),
            ["RESTART ALL TRACKERS"] = ("全部重启识别", "БАРЛЫҚ ТРЕКЕРДІ ҚАЙТА ҚОСУ"),
            ["REBOOT ALL PIS"] = ("重启所有 PI", "БАРЛЫҚ PI-ДІ ҚАЙТА ЖҮКТЕУ"),
            ["SURE? REBOOT ALL"] = ("确定全部重启？", "БӘРІН ҚАЙТА ЖҮКТЕУ КЕРЕК ПЕ?"),
            ["RESTART if a camera stops seeing tiles. REBOOT if that doesn't help (back in about a minute)."] =
                ("摄像头看不到方块时，先重启识别。仍无效再重启 PI（约一分钟后恢复）。",
                 "Камера плиткаларды көрмей қалса, трекерді қайта қосыңыз. Көмектеспесе, PI-ді қайта жүктеңіз (шамамен бір минут)."),
            ["OFF THE NETWORK"] = ("不在网络中", "ЖЕЛІДЕ ЖОҚ"),
            ["CHECKING"] = ("检查中", "ТЕКСЕРУДЕ"),
            ["TRACKING"] = ("识别正常", "ЖҰМЫС ІСТЕП ТҰР"),
            ["CAMERA VIEW OPEN"] = ("摄像头画面已打开", "КАМЕРА КӨРІНІСІ АШЫҚ"),
            ["TRACKER STOPPED"] = ("识别已停止", "ТРЕКЕР ТОҚТАҒАН"),
            ["NO SSH ACCESS"] = ("无法通过 SSH 连接", "SSH ҚОЛЖЕТІМСІЗ"),
            ["ONLINE, CHECKING"] = ("在线，检查中", "ЖЕЛІДЕ, ТЕКСЕРУДЕ"),
            ["RESTARTING"] = ("正在重启识别", "ҚАЙТА ҚОСЫЛУДА"),
            ["REBOOTING"] = ("正在重启", "ҚАЙТА ЖҮКТЕЛУДЕ"),
            ["RESTARTED"] = ("已重启", "ҚАЙТА ҚОСЫЛДЫ"),
            ["REBOOTING, BACK IN ~1 MIN"] = ("正在重启，约 1 分钟后恢复", "ҚАЙТА ЖҮКТЕЛУДЕ, ~1 МИНУТ"),
            ["NO ACCESS"] = ("无法访问", "ҚОЛЖЕТІМСІЗ"),
            ["RESTART FAILED"] = ("重启失败", "ҚАЙТА ҚОСЫЛМАДЫ"),
            ["FAILED"] = ("失败", "СӘТСІЗ"),

            // ---------- setup tab ----------
            ["MODE"] = ("模式", "РЕЖИМ"),
            ["SWITCHING RESTARTS THE GAME"] = ("切换会重新启动游戏", "АУЫСТЫРҒАНДА ОЙЫН ҚАЙТА БАСТАЛАДЫ"),
            ["In Resolume, pick the Spout source “4 Games”."] = ("在 Resolume 中选择 Spout 源“4 Games”。", "Resolume ішінде «4 Games» Spout көзін таңдаңыз."),
            ["JITTER FILTER"] = ("抖动过滤", "ДІРІЛ СҮЗГІСІ"),
            ["FILTER ON"] = ("过滤：开", "СҮЗГІ ҚОСУЛЫ"),
            ["FILTER OFF"] = ("过滤：关", "СҮЗГІ ӨШІРУЛІ"),
            ["DEAD ZONE"] = ("死区", "ӨЛІ АЙМАҚ"),
            ["SMOOTHING"] = ("平滑", "ТЕГІСТЕУ УАҚЫТЫ"),
            ["JITTER {0:0.00} CM"] = ("抖动 {0:0.00} 厘米", "ДІРІЛ {0:0.00} СМ"),
            ["JITTER · LEAVE A TILE STILL"] = ("抖动 · 请放一个方块并保持不动", "ДІРІЛ · ПЛИТКАНЫ ҚОЗҒАМАҢЫЗ"),
            ["AUTO"] = ("自动", "АВТО"),
            ["GAME"] = ("游戏", "ОЙЫН"),
            ["QUIT GAME"] = ("退出游戏", "ОЙЫННАН ШЫҒУ"),
            ["CLICK AGAIN TO QUIT"] = ("再次点击退出", "ШЫҒУ ҮШІН ТАҒЫ БАСЫҢЫЗ"),
            ["ALT+F4 ALSO QUITS FROM ANY WINDOW"] = ("ALT+F4 也可退出", "ALT+F4 ТЕ ОЙЫНДЫ ЖАБАДЫ"),

            // ---------- video out ----------
            ["VIDEO OUT"] = ("视频输出", "БЕЙНЕ ШЫҒЫСЫ"),
            ["SHOWING ON SCREEN {0}"] = ("正在屏幕 {0} 上显示", "{0}-ЭКРАНДА КӨРСЕТІЛУДЕ"),
            ["SHOWING IN A TEST WINDOW"] = ("正在测试窗口中显示", "СЫНАҚ ТЕРЕЗЕСІНДЕ КӨРСЕТІЛУДЕ"),
            ["OPENING THE VIDEO WINDOW"] = ("正在打开视频窗口", "БЕЙНЕ ТЕРЕЗЕСІ АШЫЛУДА"),
            ["WINDOW OPEN, NO PICTURE YET"] = ("窗口已打开，暂无画面", "ТЕРЕЗЕ АШЫҚ, СУРЕТ ЖОҚ"),
            ["NO SECOND MONITOR FOUND"] = ("未找到第二台显示器", "ЕКІНШІ МОНИТОР ТАБЫЛМАДЫ"),
            ["VIDEO WINDOW KEEPS CLOSING"] = ("视频窗口无法保持打开", "БЕЙНЕ ТЕРЕЗЕСІ ЖАБЫЛА БЕРЕДІ"),
            ["ONLY WORKS IN THE BUILT GAME"] = ("仅在正式版游戏中可用", "ТЕК ДАЙЫН ОЙЫНДА ІСТЕЙДІ"),
            ["STAFF SCREEN"] = ("工作人员屏幕", "ҚЫЗМЕТКЕР ЭКРАНЫ"),
            ["IDENTIFY"] = ("识别屏幕", "ЭКРАН НӨМІРІ"),
            ["REOPEN"] = ("重新打开", "ҚАЙТА АШУ"),
            ["OPEN A TEST WINDOW"] = ("打开测试窗口", "СЫНАҚ ТЕРЕЗЕСІН АШУ"),
            ["CLOSE THE TEST WINDOW"] = ("关闭测试窗口", "СЫНАҚ ТЕРЕЗЕСІН ЖАБУ"),
            ["Connect the projector, then in Windows press Win+P and choose Extend."] =
                ("连接投影仪，然后在 Windows 中按 Win+P 并选择“扩展”。", "Проекторды қосып, Windows-та Win+P басып, «Кеңейту» таңдаңыз."),

            // ---------- help ----------
            ["1 · NETWORK"] = ("1 · 网络", "1 · ЖЕЛІ"),
            ["Connect this PC and the four Pis to the same network switch. Give this PC's cable connection the address 192.168.50.1, mask 255.255.255.0."] =
                ("把这台电脑和四台 Pi 接到同一个交换机。将电脑有线网络的地址设为 192.168.50.1，掩码 255.255.255.0。",
                 "Компьютер мен төрт Pi-ді бір желі коммутаторына қосыңыз. Компьютердің кабельді желісіне 192.168.50.1 мекенжайын, 255.255.255.0 маскасын беріңіз."),
            ["THIS PC: {0}"] = ("本机：{0}", "ОСЫ КОМПЬЮТЕР: {0}"),
            ["THIS PC: {0}, MUST BE 192.168.50.1"] = ("本机：{0}，应为 192.168.50.1", "ОСЫ КОМПЬЮТЕР: {0}, 192.168.50.1 БОЛУЫ КЕРЕК"),
            ["THIS PC: NOT ON THE PI NETWORK"] = ("本机：不在 Pi 网络中", "ОСЫ КОМПЬЮТЕР: PI ЖЕЛІСІНДЕ ЕМЕС"),
            ["OPEN NETWORK SETTINGS"] = ("打开网络设置", "ЖЕЛІ БАПТАУЛАРЫН АШУ"),
            ["2 · SENSORS"] = ("2 · 传感器", "2 · СЕНСОРЛАР"),
            ["All four should say TRACKING. If one is off the network, check its power and cable. Restart and reboot are in the CAMERA tab."] =
                ("四个都应显示“识别正常”。如果某个不在网络中，请检查电源和网线。重启按钮在“摄像头”页。",
                 "Төртеуі де «ЖҰМЫС ІСТЕП ТҰР» деп тұруы керек. Біреуі желіде болмаса, қуаты мен кабелін тексеріңіз. Қайта қосу КАМЕРА бетінде."),
            ["3 · PI LOGIN"] = ("3 · PI 登录", "3 · PI КІРУ ДЕРЕКТЕРІ"),
            ["USER"] = ("用户名", "ПАЙДАЛАНУШЫ"),
            ["PASSWORD"] = ("密码", "ҚҰПИЯСӨЗ"),
            ["SHOW"] = ("显示", "КӨРСЕТУ"),
            ["COPY"] = ("复制", "КӨШІРУ"),
            ["COPIED"] = ("已复制", "КӨШІРІЛДІ"),
            ["CHANGE"] = ("更改", "ӨЗГЕРТУ"),
            ["Type the Pi password once. It stays on this PC only."] =
                ("输入一次 Pi 密码，仅保存在这台电脑上。", "Pi құпиясөзін бір рет енгізіңіз. Ол тек осы компьютерде сақталады."),
            ["4 · CAMERA VIEW"] = ("4 · 摄像头画面", "4 · КАМЕРА КӨРІНІСІ"),
            ["1. Press a sensor below and log in as above.\n2. On the Pi's desktop double-click “Camera View”. Aim the camera and turn the lens until the tiles are sharp.\n3. Double-click “Back to Tracking”, then close the window."] =
                ("1. 点击下方的传感器，用上面的账号登录。\n2. 在 Pi 桌面双击“Camera View”。对准摄像头，转动镜头直到方块清晰。\n3. 双击“Back to Tracking”，然后关闭窗口。",
                 "1. Төмендегі сенсорды басып, жоғарыдағы деректермен кіріңіз.\n2. Pi жұмыс үстелінде «Camera View» белгісін екі рет басыңыз. Камераны бағыттап, плиткалар анық көрінгенше линзаны бұраңыз.\n3. «Back to Tracking» белгісін екі рет басып, терезені жабыңыз."),
            ["5 · PICTURE"] = ("5 · 画面", "5 · СУРЕТ"),
            ["Choose the mode, and for video out the screen, in SETUP. Then line the picture up in PROJECTOR and each camera in CAMERA."] =
                ("在“设置”中选择模式；视频输出还要选择屏幕。然后在“投影仪”中对齐画面，在“摄像头”中校准每个摄像头。",
                 "БАПТАУ бетінде режимді, бейне шығысы үшін экранды таңдаңыз. Содан кейін ПРОЕКТОР бетінде суретті, КАМЕРА бетінде әр камераны теңшеңіз."),
            ["OPEN SETUP"] = ("打开设置", "БАПТАУДЫ АШУ"),
            ["Could not open it: {0}"] = ("无法打开：{0}", "Ашылмады: {0}"),

            // ---------- messages ----------
            ["Unsaved changes: Enter = save & close, Esc = discard & close"] = ("有未保存的更改：Enter 保存并关闭，Esc 放弃并关闭", "Сақталмаған өзгерістер: Enter = сақтап жабу, Esc = сақтамай жабу"),
            ["Unsaved changes: save or discard them before switching"] = ("有未保存的更改：请先保存或放弃再切换", "Сақталмаған өзгерістер бар: ауыстырмас бұрын сақтаңыз не бас тартыңыз"),
            ["Mesh mode: fine-tune nodes (M = back to corner points)"] = ("网格模式：微调节点（M = 返回角点）", "Тор режимі: түйіндерді дәлдеу (M = бұрыштарға қайту)"),
            ["Corner points"] = ("角点", "Бұрыш нүктелері"),
            ["Press C again to flatten this projector's mesh"] = ("再按一次 C 拉平此投影仪的网格", "Осы проектордың торын тегістеу үшін C пернесін тағы басыңыз"),
            ["Nothing to undo"] = ("没有可撤销的操作", "Болдырмайтын ештеңе жоқ"),
            ["Capture unfinished: press again to leave this play area"] = ("采集未完成：再按一次离开此游戏区", "Түсіру аяқталмады: бұл алаңнан шығу үшін тағы басыңыз"),
            ["Fine mesh flattened. Undo brings it back; Save keeps it"] = ("网格已拉平。撤销可恢复，保存则保留", "Тор тегістелді. Болдырмау қайтарады, сақтау қалдырады"),
            ["This projector has no fine mesh to flatten"] = ("此投影仪没有可拉平的网格", "Бұл проекторда тегістейтін тор жоқ"),
            ["Projector reset to default. Undo brings it back; Save keeps it"] = ("投影仪已恢复默认。撤销可恢复，保存则保留", "Проектор әдепкі күйге қайтарылды. Болдырмау қайтарады, сақтау қалдырады"),
            ["This projector has no default in this setup"] = ("此模式下该投影仪没有默认值", "Бұл режимде проектордың әдепкі күйі жоқ"),
            ["All projectors reset to default. Undo brings them back; Save keeps it"] = ("所有投影仪已恢复默认。撤销可恢复，保存则保留", "Барлық проектор әдепкі күйге қайтарылды. Болдырмау қайтарады, сақтау қалдырады"),
            ["The saved projector count doesn't match this setup's default"] = ("已保存的投影仪数量与此模式的默认值不符", "Сақталған проекторлар саны осы режимге сәйкес емес"),
            ["Saved. The picture moved, so check the camera on {0}"] = ("已保存。画面已移动，请检查 {0} 的摄像头", "Сақталды. Сурет жылжыды, камераны тексеріңіз: {0}"),
            ["Saved (previous calibration kept as a backup)"] = ("已保存（上一次校准已备份）", "Сақталды (алдыңғы калибрлеудің көшірмесі бар)"),
            ["SAVE FAILED - see log"] = ("保存失败，请查看日志", "САҚТАЛМАДЫ, журналды қараңыз"),
            ["Press again to load the previously saved calibration"] = ("再按一次载入上一次保存的校准", "Алдыңғы калибрлеуді жүктеу үшін тағы басыңыз"),
            ["No previous calibration saved yet"] = ("还没有保存过的校准", "Бұрын сақталған калибрлеу жоқ"),
            ["Previous calibration restored"] = ("已恢复上一次校准", "Алдыңғы калибрлеу қайтарылды"),
            ["Restore failed: {0}"] = ("恢复失败：{0}", "Қайтару сәтсіз: {0}"),
            ["Play area {0}"] = ("游戏区 {0}", "Ойын алаңы {0}"),
            ["Finish or leave the capture first"] = ("请先完成或退出采集", "Алдымен түсіруді аяқтаңыз не шығыңыз"),
            ["Input {0} (Pi {1}) now feeds {2}"] = ("传感器 {0}（Pi {1}）现在对应 {2}", "{0}-сенсор (Pi {1}) енді мынаған беріледі: {2}"),
            ["{0} takes input {1}"] = ("{0} 改用传感器 {1}", "{0} енді {1}-сенсорды алады"),
            ["{0} takes port {1}"] = ("{0} 改用端口 {1}", "{0} енді {1}-портты алады"),
            ["Its camera fit was made with the old input: check it"] = ("原校准基于旧的传感器，请检查", "Калибрлеу ескі сенсормен жасалған: тексеріңіз"),
            ["No targets can be shown for this camera: calibrate the projector first"] = ("无法为此摄像头显示目标：请先校准投影仪", "Бұл камераға нысандар көрсетілмейді: алдымен проекторды калибрлеңіз"),
            ["Press again to capture this camera from the start"] = ("再按一次从头开始采集", "Басынан түсіру үшін тағы басыңыз"),
            ["Press again to clear this camera's fit (projector-frame default until recaptured)"] = ("再按一次清除此摄像头的校准", "Осы камераның калибрлеуін өшіру үшін тағы басыңыз"),
            ["No tile seen yet"] = ("还没有看到方块", "Плитка әлі көрінбейді"),
            ["Already on the first target"] = ("已经是第一个目标", "Бұл бірінші нысан"),
            ["Capture this target first"] = ("请先采集此目标", "Алдымен осы нысанды түсіріңіз"),
            ["Put a tile on the table and leave it still for a moment first"] = ("请先在桌上放一个方块并保持不动", "Үстелге плитка қойып, біраз қозғамаңыз"),
            ["The tile looks like it's moving: leave it still and try again"] = ("方块似乎在移动：请保持不动后重试", "Плитка қозғалып тұр: қозғамай, қайталаңыз"),
            ["Radius set from measured jitter ({0:0.00} cm)"] = ("已根据测得的抖动设置半径（{0:0.00} 厘米）", "Радиус өлшенген діріл бойынша қойылды ({0:0.00} см)"),
            ["Only {0} points captured, 4 are needed: start the capture again"] = ("只采集了 {0} 个点，需要 4 个：请重新采集", "{0} нүкте ғана түсірілді, 4 керек: қайта бастаңыз"),
            ["Fit rejected: average error {0:0.0} cm. Nothing was changed: start the capture again"] = ("校准未通过：平均误差 {0:0.0} 厘米。未做更改，请重新采集", "Калибрлеу қабылданбады: орташа қате {0:0.0} см. Ештеңе өзгермеді, қайта бастаңыз"),
            ["Fit done but a point is {0:0.0} cm off: check the tile positions and capture again"] = ("校准完成，但有一个点偏差 {0:0.0} 厘米：请检查方块位置并重新采集", "Калибрленді, бірақ бір нүкте {0:0.0} см ауытқыған: плиткаларды тексеріп, қайта түсіріңіз"),
            ["Zone calibrated: saving and closing"] = ("区域校准完成：正在保存并关闭", "Аймақ калибрленді: сақталып, жабылуда"),

            // ---------- guide on the table while a camera is calibrated ----------
            ["no game running"] = ("没有运行中的游戏", "ойын қосылмаған"),
            ["slide a tile, the pink ring should sit around it"] = ("移动方块，粉色圆环应套在方块上", "плитканы жылжытыңыз, қызғылт сақина оны қоршауы керек"),
            ["not fitted"] = ("未校准", "калибрленбеген"),
            ["remove the tiles you just placed in this play area"] = ("请拿走刚放在此游戏区的方块", "осы алаңға жаңа қойған плиткаларды алыңыз"),
            ["stored ({0}/{1})  -  next in {2} s"] = ("已记录（{0}/{1}）  -  {2} 秒后下一个", "сақталды ({0}/{1})  -  келесісі {2} с кейін"),
            ["stored ({0}/{1})  -  press Next"] = ("已记录（{0}/{1}）  -  请按“下一个”", "сақталды ({0}/{1})  -  «Келесі» басыңыз"),
            ["move the tile to the yellow cross ({0}/{1})"] = ("把方块移到黄色十字上（{0}/{1}）", "плитканы сары крестке жылжытыңыз ({0}/{1})"),
            ["put a tile on the yellow cross ({0}/{1})"] = ("把方块放在黄色十字上（{0}/{1}）", "сары крестке плитка қойыңыз ({0}/{1})"),
            ["hold still {0:0}%"] = ("保持不动 {0:0}%", "қозғамаңыз {0:0}%"),
        };
    }
}
