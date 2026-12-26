using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Eck.Core.Abilities;
using Eck.Core.Ai;
using Eck.Core.Net;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Export;
using Eck.Core.Formats.Rdb;
using Eck.Core.Fonts;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Game;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Models;
using Eck.Core.Mods;
using Eck.Core.Motions;
using Eck.Core.Coop;
using Eck.Core.Playtest;
using Eck.Core.Plugins;
using Eck.Core.Physics;
using Eck.Core.Powers;
using Eck.Core.Projects;
using Eck.Core.Rules;
using Eck.Core.Talk;
using Eck.Core.Trade;

namespace Eck.Cli;

/// <summary>Command line front end of the kit (scripting, batch jobs, checks).</summary>
public static class Program
{
    private const string Help = """
        Exanima Creation Kit — консольная утилита (eck) {0}

          eck info                                  найти игру, показать версию и пакеты
          eck list <Пакет.rpk[/вложенный]> [текст]  список записей (с фильтром по имени)
          eck extract <путь> <папка> [--raw]        извлечь запись или весь пакет
                                                    (по умолчанию: текстуры → PNG, модели → GLB)
          eck model <Пакет.rpk/запись> <файл>       модель в .glb / .gltf / .obj  [--scale 0.01]
          eck texture <Пакет.rpk/запись> <файл.png> текстура в PNG  [--level N]
          eck texture replace <Пакет.rpk/запись> <картинка> --project <папка>
                                                    своя картинка вместо текстуры игры (в проект: F5 и мод)
          eck texture reset <Пакет.rpk/запись> --project <папка>
                                                    вернуть текстуру игры
          eck texture list --project <папка>        свои текстуры проекта
          eck texture build <Пакет.rpk/запись> <картинка> <файл.rfi>
                                                    файл текстуры игры с вашей картинкой (без проекта)
          eck sound replace <Sound.rpk/запись> <звук.wav> --project <папка>
                                                    свой звук WAV вместо звука игры (в проект: F5 и мод)
          eck sound reset <Sound.rpk/запись> --project <папка>
                                                    вернуть звук игры
          eck sound list --project <папка>          свои звуки проекта
          eck sound build <Sound.rpk/запись> <звук.wav> <файл.wav>
                                                    звук в виде звуков игры (PCM 16 бит, каналы как у звука игры)
          eck own add <модель.blend|.glb|.gltf|.fbx|.obj> --project <папка> [--name <название>]
                                                    своя модель в проект: файл и картинки копируются
          eck own shape <box|stairs|ramp|wall|column> --project <папка> [--size ШxВxГ] [--steps N]
                        [--opening ШxВ[xОт пола]] [--round] [--material <имя>] [--top <имя>] [--name <название>]
                                                    простая форма из материалов игры (сантиметры)
          eck own set <имя> --project <папка> [--mass <кг> | --still] [--solid | --ghost]
                                                    подвижная (падает, её можно сдвинуть; --mass 0 — обычная
                                                    масса такой вещи) или стоит на месте; твёрдая или нет
          eck own place <имя> --project <папка> [--level exanima01] --at x,y,z [--turn градусы]
                                                    поставить свою модель в уровень проекта
                                                    (без --level — в стартовую комнату)
          eck own list --project <папка>            свои модели проекта
          eck own remove <имя> --project <папка>    убрать модель из проекта (файлы — в backups)
          eck own materials                         материалы игры для форм и моделей
          eck bounds <Пакет.rpk> [текст] [--object] габариты моделей (--object: как их ставит уровень)
          eck levels                                уровни игры: файлы, число объектов, блоки
          eck level import <Resource.rpk/уровень.rfc> <проект> [название]
                                                    уровень игры → новая сцена проекта
          eck level export <проект> <сцена> <файл.rfc>
                                                    сцена-уровень → файл уровня
          eck level events <Resource.rpk/уровень.rfc | файл.rfc> [--dot граф.dot]
                                                    события уровня: триггеры, сигналы механизмов, ключи
          eck level doors <Resource.rpk/уровень.rfc | файл.rfc>
                                                    двери уровня: насколько открыты, заперты ли, мотор
          eck level walk <Resource.rpk/уровень.rfc | файл.rfc | startroom> [--project <папка>] [--at x,y,z]
                                                    где можно ходить: до какой высоты, сколько пола,
                                                    докуда дойти от точки (с --project — правка проекта)
          eck usage <ресурс>                        кто использует ресурс: модель — в каких уровнях стоит,
                                                    лежит в хранилищах, есть у существ; звук — оружие его
                                                    набора, физический материал, голос
          eck validate [--roundtrip]                проверить ресурсы игры: пакеты, модели, текстуры, звуки, землю (код 2 — есть повреждённые)
          eck project new <папка> <название>        создать проект
          eck project info <папка>                  показать проект
          eck project check <папка>                 проверить проект: уровни, сцены, правки (код 1 — есть ошибки)
          eck project snapshot <папка> [подпись]    снимок версии проекта (папка snapshots)
          eck project snapshots <папка>             снимки проекта, новые сверху (номер 1 — последний)
          eck project diff <папка> <снимок>         что изменилось в проекте после снимка (номер или имя файла)
          eck project restore <папка> <снимок>      вернуть проект к снимку (нынешнее состояние — сначала снимком)
          eck playtest <папка> [--project <проект> [--scene <сцена>]] [--fullscreen] [--sound] [--run]
                                                    тестовая копия игры (оригинал не меняется);
                                                    с --project в копию ставятся уровни проекта:
                                                    правленые в редакторе (levels/) и из сцен
          eck playtest <папка> --start-room [--no-opponent] [--project <проект>] [--run]
          eck playtest <папка> --island [--project <проект>] [--run]
                                                    игра начинается на острове (правка проекта, если есть);
          eck island <папка проекта> [--anew]       начальный уровень «остров» — в проект (новый, если его нет);
                                                    --anew — заново, прежний уходит в backups;
                                                    тестовая копия, где «Новая игра» начинается
                                                    в стартовой комнате редактора (вместо exanima01);
                                                    с --project — комната в правке проекта
          eck playtest <папка> ... --quick [--look x,z]
                                                    сразу в игру: без заставок, меню, создания персонажа
                                                    и пробуждения — он уже стоит (только сборка 0.9.5.2g);
                                                    --look — куда он смотрит (направление по x и z);
                                                    --fixed-camera — камера не поворачивается за
                                                    персонажем (для проверок по сценарию)
                                                    --runtime — с модулем игры: она на русском, язык — в её
                                                    настройках (--english — сначала английский,
                                                    --no-words — без перевода)
          eck playtest <папка> ... --quick --go-on  сразу в игру с последнего сохранения копии
          eck playtest <папка> ... --whole          вся игра целиком: главное меню, новая игра; её сохранения
                                                    отдельны от сохранений проб и ждут следующего раза
          eck playtest <папка> --level <Resource.rpk/уровень.rfc | файл.rfc> --at x,y,z [--no-torch] [--quick] [--run]
                                                    новая игра начинается в этом уровне (на месте
                                                    exanima01) в точке x,y,z (см); факел начала рядом,
                                                    если в уровне нет своих TorchA02
          eck playtest <папка> --facility [--no-creatures] [--no-lights] [--run]
                                                    то же с тестовым уровнем «Creation Kit — Systems
                                                    Test Facility» (5 зон: зал, арена, механизмы,
                                                    испытательная, точка появления)
          eck playtest <папка> ... --run --runtime [--for <секунды>]
                                                    с модулем игры (только 0.9.5.2g, только чтение):
                                                    позиция персонажа в Userdata\eck_runtime.log;
                                                    --for — закрыть игру через столько секунд
          eck playtest <папка> ... --bodies [--as <номер>] [--view game|behind|eyes]
                                                    вселяться в существ (B) и полоски здоровья (H);
                                                    --as 8000002D — начать в теле этого существа
          eck playtest <папка> ... --together host|<адрес> [--name <имя>] [--this-computer]
                                                    игра вместе: хозяин или гость у него (адрес — с
                                                    портом через двоеточие, если он другой); хозяин
                                                    с --this-computer — только на этом компьютере
          eck runtime <папка копии>                 что сообщил модуль игры: включился ли, позиция
          eck facility [--out <файл.rfc>] [--no-creatures] [--no-lights]
                                                    план тестового уровня по зонам (что и где стоит);
                                                    --out — записать файл уровня для просмотра
          eck items [текст] [--project <проект>]    предметы игры (objdb.rdb): номер, вид, имя, цена;
                                                    с --project — и свои предметы проекта
          eck items show <номер> [--project <проект>]
                                                    поля предмета: как в игре и правка проекта
          eck items new <проект> <номер> "<название>"
                                                    свой предмет, сделанный из предмета игры
          eck items own <проект>                    свои предметы проекта
          eck items own <проект> <номер> [--model <имя>|game] [--kind <тип>|game] [--draw <число>|game]
                                                    его модель (своя модель проекта или модель игры), тип и
                                                    хват оружия (0x11 — клинок одной рукой…, eck items kinds),
                                                    другой набор деталей (у оружия из деталей)
          eck items remove <проект> <номер>         убрать свой предмет (если его нет в уровнях проекта)
          eck items place <проект> <номер> [--level exanima01] --at x,y,z [--turn градусы]
                                                    положить предмет в уровень проекта (без --level —
                                                    в стартовую комнату)
          eck items kinds                           типы оружия: как его держат и чем оно бьёт
          eck items set <проект> <номер> <поле> <число|game>
          eck items set <проект> <номер> name|description "<текст>"|game
                                                    своё название или описание предмета в игре
                                                    (русские буквы в копии рисует комплект)
                                                    изменить поле предмета в проекте (game — как в
                                                    игре); в игру идёт по F5 / eck playtest --project
          eck items food <проект>                   еда и питьё проекта и готовые образцы
          eck items food <проект> new "<образец>"   сделать свой предмет по образцу («Кружка пива»…)
          eck items food <проект> <номер> <сытность 0…50|нет> [--drink]
                                                    вещь можно съесть (--drink — выпить): сколько жира
                                                    она даёт, % пути от худого до толстого
          eck body <проект> [--grows on|off] [--begins frail|made] [--pace slow|usual|quick]
                                                    развитие тела героя: растёт ли, с какого тела он
                                                    начинает, как быстро; без ключей — как сейчас и что
                                                    умеет каждое из четырёх тел
          eck mod build <проект> [файл.eckmod] [--name <название>] [--name-en <название по-английски>] [--author <автор>] [--version <версия>]
                        [--description <текст>] [--start-room [--opponent]] [--requires <мод.eckmod>]... [--no-check]
                                                    мод для игроков: только разница с файлами игры
                                                    и правки предметов (файлов игры в нём нет);
                                                    сначала — проверка проекта: с ошибками мод не
                                                    собирается (--no-check — без проверки);
                                                    --start-room — новая игра в стартовой комнате;
                                                    --requires — мод, без которого этот не ставится
                                                    (его версия или новее; можно несколько раз; без
                                                    него — моды, запомненные редактором для проекта)
          eck mod info <файл.eckmod> [нужные моды.eckmod]...
                                                    что меняет мод, что требует и подходит ли он к
                                                    этой игре (вместе с указанными модами)
          eck mod install <папка> <файл.eckmod>... [--window] [--run] [--plain] [--helper <установщик.exe>]
                                                    отдельная копия игры с модами (оригинал не
                                                    меняется, у копии свои сохранения); --window —
                                                    игра в окне 1280×720 без звука (для проверок);
                                                    --plain — копия без других модов: игра как есть.
                                                    Сетевая игра, сохранение и загрузка — моды
                                                    комплекта, встают в каждую копию (--no-network,
                                                    --no-saves — без них); --helper — установщик одним
                                                    файлом: он пересобирает копию, когда моды
                                                    переключают в её меню (без ключа — из комплекта)
          eck mod list <папка>                      моды, которые знает копия: включён ли, стоит ли;
                                                    файлы .eckmod из её папки Mods — в список
          eck mod switch <папка> <мод> on|off       включить или выключить (как в меню «Моды» игры)
          eck mod apply <папка> [--run]             пересобрать копию с включёнными модами: сохранения
                                                    и настройки остаются, при ошибке копия прежняя
          eck mod remove <папка> [--delete-saves]   удалить копию с модами (сохранения остаются,
                                                    если не сказано иначе)
          eck mod game <проект> <папка> [ещё.eckmod]... [--name <название>] [--author <автор>] [--version <версия>]
                       [--start-room [--opponent]] [--no-network] [--no-saves] [--no-views]
                       [--window] [--run] [--helper <установщик.exe>]
                                                    сборка игры: всё из проекта — мод, а из него, модов
                                                    комплекта (сетевая игра, сохранение и загрузка,
                                                    виды из-за плеча и из глаз; --no-… — без них) и
                                                    других модов — отдельная игра; та же папка второй
                                                    раз — обновить, сохранения остаются
          eck mod kit <папка>                       файлы модов самого комплекта: сетевая игра,
                                                    сохранение и загрузка, виды — каждый отдельно, их
                                                    можно раздавать
          eck font <папка игры> <файл.ttf>         шрифт игры (из Exanima.exe или Resource.rpk) в TTF
                                                    для оформления редактора; русские буквы есть
                                                    только у игры с русификатором. Редактор берёт
                                                    файл userdata/fonts/exanima-font.ttf
          eck coop [--launcher <путь к Exanima Co-op.exe>] [--start]
                                                    совместная игра: проверить мод UEMM (версия, файлы,
                                                    чужие загрузчики, Steam); --start — открыть его лаунчер

          eck plugins [--plugins <папка>]          плагины комплекта: какие загружаются, что добавляют,
                                                    почему другие не загружаются (по умолчанию —
                                                    userdata/plugins рядом с редактором)
          eck plugins run <инструмент> [--level <уровень> [--project <папка>] [--select object:3,placement:5]]
                                                    выполнить инструмент плагина (по названию); --level —
                                                    дать ему уровень для правки (правка проекта или игры),
                                                    --select — выбранные записи; изменённый уровень
                                                    сохраняется в проект (игра не меняется)
          eck plugins export <экспорт> <ресурс> <файл>
                                                    сохранить ресурс игры через экспорт плагина
          eck plugins import <импорт> <файл> <куда> преобразовать внешний файл импортом плагина

          eck script check "<скрипт>"               проверить скрипт игры: знаки, скобки, «;» в конце,
                                                    имена функций (есть ли они в игре)
          eck script blocks ["<скрипт>"] [--plugins <папка>]
                                                    блоки скрипта (комплекта и плагинов); со скриптом —
                                                    на какие блоки он раскладывается
          eck script list <проект>                  скрипты проекта (папка scripts) и где они стоят
          eck script save <проект> <имя> "<скрипт>" сохранить скрипт в проект (старый текст — в backups)
          eck script remove <проект> <имя>          убрать скрипт из проекта (копия — в backups)

          eck powers                                силы игры: деревья (pwr_*.pwr) и силы, которые
                                                    умеет exe, со стоимостью в фокусе
          eck powers show <домен> [--project <п>]   узлы дерева: сила, привязка, техника, требования
                                                    (домен: mind | force | energy | displace)
          eck powers check <файл.pwr> [<домен>]     проверить файл дерева (то, на чём игра сломается)
          eck powers cost <проект> <сила> <% | game>
                                                    стоимость силы в проекте (сила — номер, например
                                                    201, или английское имя): в копии и в моде

          eck physics show <Пакет.rpk/модель> [--project <п>]
                                                    физические тела модели: масса, центр масс, шары
                                                    столкновений, связи, физический материал
          eck physics world <проект> [--gravity <м/с²>] [--resistance <%>] [--friction <число>] [--reset]
                                                    физика всего мира в тестовой копии: тяжесть (9,81),
                                                    сопротивление — сколько скорости гаснет за секунду (57,4 %),
                                                    трение вещей (0,75); game — как в игре
          eck physics density <проект> <Пакет.rpk/модель> <тело> <кг/м³ | game>
                                                    то же через плотность: масса = плотность × объём сетки
          eck physics mass <проект> <Пакет.rpk/модель> <тело> <кг | game>
                                                    масса тела (номер с 1) в проекте
          eck physics material <проект> <Пакет.rpk/модель> <материал> <код | game>
                                                    физический материал (stn, mtl, wod …) поверхности
          eck physics link <проект> <Пакет.rpk/модель> <тело> <связь> [--length <см>]
                           [--strength <ч>] [--softness <ч>] | game
                                                    связь тела (номер с 1, eck physics show): длина
                                                    троса, сила, мягкость; game — как в игре

          eck races list [--project <п>]            расы игры: скорости, здоровье, сила, масса, равновесие…
          eck races set <проект> <раса> <поле> <число | game>
                                                    характеристика расы в проекте (раса — номер или имя, поле —
                                                    walk, run, sprint, back, health, strength, tempo, mass, size,
                                                    balance, stiffness, grip, reach): F5 и мод
          eck races reset <проект> [раса]           вернуть расу (или все) к игре

          eck abilities [<проект>]                  свои способности проекта; без проекта — заготовки
          eck abilities add <проект> <заготовка>    способность из заготовки в проект (F5 и мод)
          eck abilities check <проект>              что с ними не так и что получит модуль игры
          eck rules [<проект>]                      свои события уровней; без проекта — заготовки
          eck rules add <проект> <уровень> <заготовка>  событие из заготовки (уровень: exanima02 или startroom)
          eck rules check <проект>                  что с ними не так и что получит модуль игры
          eck trade <проект> [--level <уровень>]    торговцы уровней проекта; --sample — что у них может быть;
                                                    --who <номер существа> [--name <имя>] [--goods Armour,Clothes]
                                                    [--rank Any|Simple|Good|Best] [--amount Few|Usual|Many]
                                                    [--asks %] [--gives %] [--purse <медных>] [--every <минут>]
                                                    [--always 18x2,31x3] — существо торгует; --remove — больше нет;
                                                    --money <медных> — сколько у героя в начале новой игры
          eck sky [<проект>]                        небо и погода уровней проекта; без проекта — готовые
          eck sky <проект> <уровень> <готовое|none> небо уровню (exanima02, arena или startroom); поправить готовое:
              [--hour 17.5] [--turn 90] [--clouds 40] [--rain 60] [--fog 120] [--wind 30] [--day 20] [--indoors]
              проценты, метры, градусы; --day — за сколько минут проходят сутки; --indoors — звуки как в подземелье
          eck ground <проект> <уровень>             земля уровня: набор, краски, сколько своего (уровень: exanima01 или startroom)
          eck ground <проект> <уровень> <мазки…>    мазки кисти подряд, всё в сантиметрах: cells x z радиус (или cells all) —
              земля вместо пола; raise|lower|rough x z радиус высота; level x z радиус высота; smooth|hole|fill|clean|dry
              x z радиус; paint x z радиус "Mat Rock"; water x z радиус глубина (стоячая), sea — то же с волнами; palette UWA1 — набор новой земли

          eck talk list [--project <папка>]         разговоры игры и готовые; с --project — свои: у кого, замечания
          eck talk show <номер|имя> [--project <папка>]
                                                    разговор текстом: темы, реплики, условия, что происходит
          eck talk new <проект> <готовый> [название]
                                                    новый разговор (plain, companion, keeper, witness, empty)
          eck talk give <проект> <разговор|none> <существо> [--level exanima01]
                                                    дать разговор существу уровня (без --level — в стартовой комнате)
          eck talk tie <проект> <враг|нейтральный|союзник|компаньон> <существо> [--level exanima01]
                                                    кто это существо игроку
          eck talk remove <проект> <разговор>       убрать разговор из проекта
          eck anim list [--race <раса>] [--hold <хват>]
                                                    движения расы: шаг, бег, удары, падения… (хват: empty, one,
                                                    shield, torch, two-weapons, two, two-blade, greatsword, pole)
          eck anim export <файл.glb> [--race <раса>] [--hold <хват>] [--motion <имя>] [--all]
                                                    тело расы на своём скелете с движениями — в GLB (Блендер);
                                                    --motion — одно, --all — все 369 движений игры на одном теле
          eck anim import <файл.blend|.fbx|.glb|.bvh> --project <папка> [--action <имя>] [--name <название>]
                                                    своё движение в проект (читает Блендер): подгоняется под тело игры;
                                                    его играет блок «Своё движение» способности или события
          eck anim read <файл> [--action <имя>]     что комплект видит в файле движения (без проекта)
          eck anim own --project <папка>            свои движения проекта
          eck anim remove <название> --project <папка>
                                                    убрать движение из проекта (файлы — в backups)

          eck ai level <Пакет.rpk/уровень.rfc | файл.rfc> [--project <п>]
                                                    существа уровня: агрессия, смелость, умение, силы
                                                    в бою, отношение к игроку и что решит код игры
          eck ai engine <проект> [--detect <м>] [--keep <м>] [--hostility <×>] [--restraint <×>] [--memory <×>]
                        [--chase-still <м>] [--chase-moving <м>] [--reset]
                                                    числа ИИ движка в проекте (в тестовой копии и
                                                    в моде; --reset — вернуть числа игры)
          eck ai rules [--project <п>]              как движок замечает, теряет, ищет врага и гонится за
                                                    ним (в метрах и секундах, с числами проекта)

          eck net demo [--seconds 20] [--latency 100] [--jitter 20] [--loss 5] [--clients 2] [--no-predict] [--no-interp]
                                                    сетевой прототип (§16) на имитации сети: сервер,
                                                    игроки-боты, замер синхронизации
          eck net host [--address 127.0.0.1] [--port 47610] [--seconds 60]
                                                    сервер прототипа по UDP (не игра: свой мир-комната)
          eck net join <адрес:порт> [--name Игрок] [--seconds 30]
                                                    игрок-бот на сервер прототипа
          eck net manifest <Пакет.rpk/уровень.rfc> [--project <п> | --out <файл.json>]
                                                    сетевое описание уровня: id, тип, состояние,
                                                    правила синхронизации и появления, события связей

        Общие параметры: --game <папка игры> (иначе ECK_GAME_DIR или поиск через Steam), --verbose
        Пути ресурсов: Objects.rpk/apothshelf01, Resource.rpk/common.rml/_black
        """;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        // English for whoever has chosen it in the editor (its console says so), or as Windows speaks: what is written out is turned line by line (0.9.60)
        Eck.Core.Language.Tongue.Speak(Environment.GetEnvironmentVariable("ECK_LANGUAGE") is { Length: > 0 } language ? language == "en" : Eck.Core.Language.Tongue.EnglishAtFirst);
        if (Eck.Core.Language.Tongue.English)
        {
            Console.SetOut(new TurnedWriter(Console.Out));
            Console.SetError(new TurnedWriter(Console.Error));
        }
        // as in the editor: its console shows this output in the game's font, which has no no-break space
        Eck.Core.IO.KitCulture.Use();
        var opts = Options.Parse(args);
        Log.Written += e =>
        {
            if (e.Level >= LogLevel.Warning || (opts.Verbose && e.Level >= LogLevel.Debug))
                Console.Error.WriteLine(Log.Format(e));
        };
        try
        {
            return opts.Positional.FirstOrDefault() switch
            {
                "info" => Info(opts),
                "list" => List(opts),
                "extract" => Extract(opts),
                "model" => Model(opts),
                "bounds" => Bounds(opts),
                "levels" => Levels(opts),
                "level" => Level(opts),
                "untextured" => Untextured(opts),
                "texture" => Texture(opts),
                "sound" => SoundCommand(opts),
                "own" => OwnCommand(opts),
                "validate" => Validate(opts),
                "usage" => UsageOf(opts),
                "project" => Project(opts),
                "playtest" => Playtest(opts),
                "runtime" => Runtime(opts),
                "facility" => Facility(opts),
                "coop" => Coop(opts),
                "items" => Items(opts),
                "mod" => Mod(opts),
                "font" => Font(opts),
                "plugins" => Plugins(opts),
                "powers" => Powers(opts),
                "physics" => Physics(opts),
                "script" => Script(opts),
                "ai" => Ai(opts),
                "races" => Races(opts),
                "anim" => Anim(opts),
                "body" => Body(opts),
                "talk" => Talk(opts),
                "abilities" => AbilitiesCommand(opts),
                "rules" => RulesCommand(opts),
                "sky" => SkyCommand(opts),
                "trade" => TradeCommand(opts),
                "island" => IslandCommand(opts),
                "ground" => GroundCommand(opts),
                "net" => Net(opts),
                null or "help" or "-h" or "--help" => Usage(0),
                var other => Fail($"Неизвестная команда «{other}»"),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or InvalidDataException or FormatException or ArgumentException or Eck.Core.IO.EckFormatException)
        {
            return Fail(Eck.Core.IO.SafeFiles.Explain(ex));
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // Windows refused to start a program (the game copy, the co-op launcher): blocked, damaged or not a program
            return Fail($"Windows не запустил программу: {ex.Message}");
        }
    }

    private static int Usage(int code)
    {
        Console.WriteLine(string.Format(Help, KitInfo.Version));
        return code;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("Ошибка: " + message);
        return 1;
    }

    private static GameData OpenGame(Options o)
    {
        var dir = o.Get("game") ?? Environment.GetEnvironmentVariable("ECK_GAME_DIR") ?? SteamLocator.FindGameDirectories().FirstOrDefault();
        if (dir == null)
            throw new IOException("Игра не найдена. Укажите папку: --game \"D:\\...\\Exanima\"");
        var install = GameInstall.TryOpen(dir, out var problem) ?? throw new IOException(problem);
        // the project's own items are items like the game's for every command that is told the project
        var project = o.Get("project") is { } at ? EckProject.Load(at) : null;
        var game = GameData.Open(install);
        ItemEdits.Show(game, project);
        return game;
    }

    private static int Info(Options o)
    {
        var found = SteamLocator.FindGameDirectories();
        Console.WriteLine($"Найдено установок игры: {found.Count}");
        foreach (var f in found)
            Console.WriteLine("  " + f);
        using var game = OpenGame(o);
        var v = game.Install.Version;
        Console.WriteLine($"Папка:   {game.Install.Directory}");
        Console.WriteLine($"Версия:  {v.Label} (версия файла {v.FileVersion}, сборка Steam {game.Install.SteamBuildId ?? "?"})");
        Console.WriteLine($"SHA-256: {v.Sha256}");
        Console.WriteLine(v.Known != null ? $"Статус:  проверенная сборка — {v.Known.Notes}" : "Статус:  сборка не проверена комплектом — чтение файлов должно работать, но гарантий нет");
        Console.WriteLine("Пакеты:");
        foreach (var name in game.PackageNames)
        {
            var p = game.Package(name);
            Console.WriteLine($"  {name,-18} {p.Entries.Count,6} записей  {p.Length / 1048576.0,9:F1} МБ");
        }
        return 0;
    }

    private static int List(Options o)
    {
        var target = o.Arg(1, "пакет");
        var filter = o.Positional.ElementAtOrDefault(2);
        using var game = OpenGame(o);
        var parts = target.Replace('\\', '/').Split('/', 2);
        var archive = parts.Length == 2 ? game.Nested(parts[0], parts[1]) : game.Package(parts[0]);
        int n = 0;
        foreach (var e in archive.Entries)
        {
            if (filter != null && !e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            Console.WriteLine($"{e.Name,-18} {e.Size,12:N0}");
            n++;
        }
        Console.WriteLine($"— записей: {n} из {archive.Entries.Count}");
        return 0;
    }

    private static int Extract(Options o)
    {
        var path = o.Arg(1, "путь");
        var outDir = Path.GetFullPath(o.Arg(2, "папка"));
        var mode = o.Has("raw") ? ExtractMode.Raw : ExtractMode.Convert;
        using var game = OpenGame(o);
        var ex = new Extractor(game);
        var parts = path.Replace('\\', '/').Split('/');
        bool wholePackage = parts.Length == 1 || (parts.Length == 2 && game.IsMaterialLibrary(parts[0], parts[1]) && !o.Has("entry"));
        if (wholePackage)
        {
            var sw = Stopwatch.StartNew();
            var res = ex.ExtractPackage(parts[0].EndsWith(".rpk", StringComparison.OrdinalIgnoreCase) ? parts[0] : parts[0] + ".rpk",
                parts.Length == 2 ? parts[1] : null, outDir, mode,
                new Progress<(int Done, int Total, string Current)>(p => { if (p.Done % 200 == 0) Console.Error.Write($"\r{p.Done}/{p.Total}"); }));
            Console.Error.WriteLine();
            Console.WriteLine($"Извлечено файлов: {res.Files}, ошибок: {res.Failed}, {res.Bytes / 1048576.0:F1} МБ за {sw.Elapsed.TotalSeconds:F1} с → {outDir}");
            foreach (var e in res.Errors)
                Console.WriteLine("  " + e);
            return res.Failed == 0 ? 0 : 2;
        }
        foreach (var f in ex.ExtractOne(AssetPath.Parse(path), outDir, mode))
            Console.WriteLine(f);
        return 0;
    }

    private static int Model(Options o)
    {
        var path = AssetPath.Parse(o.Arg(1, "модель"));
        var file = Path.GetFullPath(o.Arg(2, "файл"));
        float scale = float.Parse(o.Get("scale") ?? "0.01", System.Globalization.CultureInfo.InvariantCulture);
        using var game = OpenGame(o);
        var rfc = game.ReadModel(path);
        var model = ModelBuilder.Build(rfc);
        if (model.IsEmpty)
            throw new InvalidDataException("В файле нет встроенных сеток (возможно, это уровень со ссылками на объекты)");
        var src = new GameTextureSource(game, rfc, path);
        if (file.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
            ModelExport.SaveObj(model, file, src.Get, scale);
        else
            ModelExport.SaveGltf(model, file, src.Get, scale);
        Console.WriteLine($"{file}: частей {model.Parts.Count}, вершин {model.VertexCount}, треугольников {model.TriangleCount}, " +
                          $"размер {model.Size.X:F0}×{model.Size.Y:F0}×{model.Size.Z:F0} ед.");
        foreach (var m in model.MaterialNames)
        {
            var t = game.FindDiffuseTexture(m, rfc, path);
            Console.WriteLine($"  материал {m,-18} → {(t == null ? "без текстуры" : t.Path + (t.Guessed ? " (догадка)" : ""))}");
        }
        foreach (var w in model.Warnings)
            Console.WriteLine("  предупреждение: " + w);
        return 0;
    }

    /// <summary>Level files of the game (Resource.rpk): size, placed objects, top-level chunks.</summary>
    private static int Levels(Options o)
    {
        using var game = OpenGame(o);
        int found = 0;
        foreach (var path in LevelScene.FindLevels(game))
        {
            var data = game.Read(path);
            var rfc = RfcReader.Parse(data);
            found++;
            var parts = rfc.Chunks.Select(c => c switch
            {
                RfcNodesChunk n => $"узлы×{n.Nodes.Count}",
                RfcPlacementsChunk p => $"объекты×{p.Items.Count}",
                RfcRawTopChunk r => $"{RfcChunkTypes.Describe(r.Type)}[{r.Chunk.Data.Length}]",
                _ => RfcChunkTypes.Describe(c.Type),
            });
            Console.WriteLine($"{path,-30} {data.Length,10:N0}  {string.Join("  ", parts)}");
        }
        Console.WriteLine($"— уровней: {found}");
        return 0;
    }

    private static int Level(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "import":
            {
                var source = AssetPath.Parse(o.Arg(2, "уровень"));
                var project = EckProject.Load(o.Arg(3, "проект"));
                using var game = OpenGame(o);
                var rfc = RfcReader.Parse(game.Read(source));
                var objlib = game.Package(LevelScene.Library).Entries.ToDictionary(e => e.Name, e => e.Name, StringComparer.OrdinalIgnoreCase);
                var name = o.Positional.ElementAtOrDefault(4) ?? Path.GetFileNameWithoutExtension(source.Entry);
                var scene = LevelScene.Import(rfc, source, name, n => objlib.GetValueOrDefault(n));
                var (rel, _) = project.AddScene(scene);
                Console.WriteLine($"Уровень {source} → сцена «{scene.Name}» ({rel}): объектов {scene.Objects.Count}");
                return 0;
            }
            case "export":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var sceneArg = o.Arg(3, "сцена");
                var rel = project.FindScene(sceneArg) ?? throw new ArgumentException($"В проекте нет сцены «{sceneArg}»");
                var file = Path.GetFullPath(o.Arg(4, "файл"));
                using var game = OpenGame(o);
                var built = LevelPlaytest.Build(game, project, [rel]);
                if (built.Count == 0)
                    throw new InvalidDataException($"Сцена «{sceneArg}» не основана на уровне игры — экспортировать как уровень нечего");
                Eck.Core.IO.SafeFiles.WriteAllBytes(file, built[0].Data);
                Console.WriteLine($"{file}: уровень {built[0].Target}, объектов {built[0].Objects}, {built[0].Data.Length:N0} байт");
                return 0;
            }
            case "events":
            {
                // the level's events (ТЗ §11): triggers, signals of mechanisms, keys of doors
                using var game = OpenGame(o);
                var arg = o.Arg(2, "Resource.rpk/уровень.rfc или файл.rfc");
                var file = RfcReader.Parse(File.Exists(arg) ? File.ReadAllBytes(arg) : game.Read(AssetPath.Parse(arg)));
                var globals = LevelObjects.Globals.Load(game);
                var objects = LevelObjects.Read(file, globals);
                var events = LevelEvents.Of(file, objects, globals);
                Console.WriteLine($"{arg}: событий {events.Count}");
                if (o.Get("dot") is { } dot)
                {
                    // the graph of the events for Graphviz (0.9.33)
                    var graph = LevelEventGraph.Build(events);
                    var to = Path.GetFullPath(dot);
                    Eck.Core.IO.SafeFiles.WriteAllBytes(to, new System.Text.UTF8Encoding(false).GetBytes(graph.ToDot(Path.GetFileNameWithoutExtension(arg))));
                    Console.WriteLine($"граф: коробок {graph.Nodes.Count}, стрелок {graph.Edges.Count} → {to} (нарисовать: dot -Tsvg «{Path.GetFileName(to)}» -o граф.svg)");
                    return 0;
                }
                foreach (var g in events.GroupBy(e => e.Kind).OrderBy(g => g.Key))
                {
                    Console.WriteLine($"  {LevelEvents.KindText(g.Key)} ({g.Count()}):");
                    foreach (var e in g)
                        Console.WriteLine($"    №{e.Subject.Index + 1}: когда {e.When} → {e.Then}");
                }
                return 0;
            }
            case "doors":
            {
                // the doors of a level: how open their leaves stand, locks, motors (0.9.50)
                using var game = OpenGame(o);
                var arg = o.Arg(2, "Resource.rpk/уровень.rfc или файл.rfc");
                var file = RfcReader.Parse(File.Exists(arg) ? File.ReadAllBytes(arg) : game.Read(AssetPath.Parse(arg)));
                var globals = LevelObjects.Globals.Load(game);
                var own = file.ObjectDb?.Templates is { } templates ? Eck.Core.Formats.Rdb.RdbDatabase.Parse(templates) : null;
                var models = new Dictionary<string, RfcFile>(StringComparer.OrdinalIgnoreCase);
                var doors = LevelObjects.Read(file, globals).Where(d => d is { Category: LevelObjectKind.Door, ModelPath: not null }).ToList();
                Console.WriteLine($"{arg}: дверей {doors.Count}");
                foreach (var d in doors)
                {
                    if (!models.TryGetValue(d.Model!, out var model))
                        models[d.Model!] = model = game.ReadModel(d.ModelPath!.Value);
                    var inst = d.Instance;
                    var leaves = DoorLeaf.Read(model, inst.LocalMatrix, inst.SubChunks).Select(l =>
                        l.Opening * l.Leaf.Travel is var by && by < 1 ? "закрыта" : l.Opening > 0.985f ? "настежь" : $"открыта на {by.ToString("0", CultureInfo.InvariantCulture)} {(l.Leaf.Slides ? "см" : "°")}");
                    uint flags = DoorPart.Flags((inst.UsesLevelTemplate ? own : globals.Database)?.Part(inst.TemplateId, Eck.Core.Formats.Rdb.RdbPart.Door) ?? []);
                    var marks = new List<string>();
                    if ((inst.Variant & 1) != 0) marks.Add("заперта");
                    if ((flags & DoorPart.Motor) != 0) marks.Add("мотор");
                    if ((flags & DoorPart.SelfLocks) != 0) marks.Add("запирается сама");
                    if ((flags & DoorPart.NoHand) != 0) marks.Add("рукой не взять");
                    if (file.Grid is { } grid && GridBrush.DoorwayOf(grid, inst.LocalMatrix) == null) marks.Add("не в проёме");
                    Console.WriteLine($"  №{d.Index + 1} {d.Label} ({inst.Position.X:0}, {inst.Position.Y:0}, {inst.Position.Z:0}): {string.Join(" / ", leaves)}{(marks.Count > 0 ? "; " + string.Join(", ", marks) : "")}");
                }
                return 0;
            }
            case "walk":
            {
                // the game's own map of where people walk (0.9.48)
                using var game = OpenGame(o);
                var arg = o.Arg(2, "Resource.rpk/уровень.rfc, файл.rfc или startroom");
                var project = o.Get("project") is { } dir ? EckProject.Load(dir) : null;
                var source = arg.Equals("startroom", StringComparison.OrdinalIgnoreCase) ? StartRoomLevel.ProjectSource
                    : File.Exists(arg) ? new AssetPath("Resource.rpk", Path.GetFileName(arg)) : AssetPath.Parse(arg);
                var data = File.Exists(arg) ? File.ReadAllBytes(arg)
                    : project?.FindLevel(source) is { } entry && File.Exists(project.LevelPath(entry)) ? File.ReadAllBytes(project.LevelPath(entry))
                    : StartRoomLevel.IsProjectSource(source) ? StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)) : game.Read(source);
                var file = RfcReader.Parse(data);
                var own = project != null ? OwnModels.BuildModels(game, project).Where(b => b.Target.Package == GameData.OwnModels)
                    .ToDictionary(b => b.Target.Entry, b => b.Data, StringComparer.OrdinalIgnoreCase) : [];
                var from = new List<System.Numerics.Vector3>();
                if (o.Get("at") is { } at)
                {
                    var p = at.Split(',').Select(v => float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                    if (p.Length != 3)
                        throw new ArgumentException("--at — три числа через запятую: x,y,z (см)");
                    from.Add(new(p[0], p[1], p[2]));
                }
                else if (StartRoomLevel.IsProjectSource(source) || source.Equals(StoryStart.Level))
                    from.Add(StoryStart.Player);
                else
                    from.AddRange(LevelCreatures.Read(file).Select(c => c.Position));
                var walk = WalkArea.Of(game, file, source, n => own.TryGetValue(n, out var bytes) ? RfcReader.Parse(bytes) : null, from,
                    LevelGrounds.Find(project, source) is { } land ? Ground.Apply(LevelGrounds.GameFile(game, source), land).Write() : null);
                var (all, reached) = walk.Metres();
                Console.WriteLine($"{arg}: ходить можно до {walk.Heights.Walkable} см от нуля уровня" + (walk.Heights != walk.Was ? $" (в игру он пойдёт выше: в файле {walk.Was.Walkable})" : ""));
                Console.WriteLine($"  где можно стоять: {all:N0} м²; от {(o.Get("at") != null ? "точки" : from.Count == 1 ? "начала игры" : $"существ уровня ({from.Count})")} дойти до {reached:N0} м²" +
                                  (all > 0 ? $" ({100 * reached / all:0} %)" : ""));
                Console.WriteLine($"  шаг вверх — до {WalkMap.StepUp * WalkMap.Step} см, над головой — {WalkMap.Headroom * WalkMap.Step} см; двери считаются открытыми, вещи — не в счёт");
                return 0;
            }
            default:
                return Fail("Нужно: eck level import <Resource.rpk/уровень.rfc> <проект> [название] | eck level export <проект> <сцена> <файл.rfc> | " +
                            "eck level events <Resource.rpk/уровень.rfc | файл.rfc> [--dot граф.dot] | eck level doors <Resource.rpk/уровень.rfc | файл.rfc> | eck level walk <уровень | startroom> [--project <папка>] [--at x,y,z]");
        }
    }

    /// <summary>Research: materials of a level's objects that have no colour or opacity texture, with their layer kinds.</summary>
    private static int Untextured(Options o)
    {
        var level = AssetPath.Parse(o.Arg(1, "уровень"));
        using var game = OpenGame(o);
        var names = RfcReader.Parse(game.Read(level)).Placements.Select(p => p.Name.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var seen = new Dictionary<string, (int Objects, string Layers)>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
        {
            var path = new AssetPath(LevelScene.Library, n);
            RfcFile rfc;
            try { rfc = game.ReadModel(path); }
            catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or KeyNotFoundException) { continue; }
            foreach (var m in ModelBuilder.Build(rfc, true).MaterialNames)
            {
                if (game.FindDiffuseTexture(m, rfc, path) != null || game.FindOpacityTexture(m, rfc) != null)
                    continue;
                var (mat, src) = game.FindMaterial(m, rfc);
                var layers = mat == null ? "материал не найден" : string.Join(", ", mat.Layers.Select(l => $"{l.KindName} {l.Texture}")) + $" [{src}]";
                seen[m] = (seen.GetValueOrDefault(m).Objects + 1, layers);
            }
        }
        foreach (var (m, (count, layers)) in seen.OrderByDescending(x => x.Value.Objects))
            Console.WriteLine($"{m,-18} объектов {count,4}  {layers}");
        Console.WriteLine($"— объектов в уровне (разных): {names.Count}, материалов без текстуры: {seen.Count}");
        return 0;
    }

    /// <summary>Bounds of every model of a package relative to the model origin (where the game places it).</summary>
    private static int Bounds(Options o)
    {
        var pkg = o.Arg(1, "пакет");
        var filter = o.Positional.ElementAtOrDefault(2);
        using var game = OpenGame(o);
        var archive = game.Package(pkg);
        int models = 0, onFloor = 0, centred = 0, failed = 0, multiRoot = 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Console.WriteLine($"{"модель",-18} {"min x",8} {"min y",8} {"min z",8} {"max x",8} {"max y",8} {"max z",8}");
        foreach (var e in archive.Entries)
        {
            if (filter != null && !e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            var path = new AssetPath(archive.DisplayName, e.Name);
            if (!Eck.Core.Formats.Rfc.RfcReader.LooksLikeRfc(archive.ReadHead(e, 4)))
                continue;
            ModelData model;
            int roots;
            try
            {
                var rfcFile = game.ReadModel(path);
                model = ModelBuilder.Build(rfcFile, o.Has("object"));
                roots = rfcFile.Nodes.Count(n => n.Parent == 0);
            }
            catch (Exception ex) when (ex is Eck.Core.IO.EckFormatException or InvalidDataException)
            {
                failed++;
                continue;
            }
            if (model.IsEmpty)
                continue;
            models++;
            var a = model.BoundsMin;
            var b = model.BoundsMax;
            if (Math.Abs(a.Y) <= 5)
                onFloor++;
            if (Math.Abs(model.Center.X) <= 5 && Math.Abs(model.Center.Z) <= 5)
                centred++;
            if (roots > 1)
                multiRoot++;
            Console.WriteLine(string.Format(inv, "{0,-18} {1,8:F1} {2,8:F1} {3,8:F1} {4,8:F1} {5,8:F1} {6,8:F1}  корней {7}", e.Name, a.X, a.Y, a.Z, b.X, b.Y, b.Z, roots));
        }
        Console.WriteLine($"— моделей: {models}; низ на высоте 0 (±5): {onFloor}; середина по X/Z у начала координат (±5): {centred}; с несколькими корнями: {multiRoot}; не прочитано: {failed}");
        return 0;
    }

    /// <summary>eck sound replace | reset | list | build (0.9.42).</summary>
    private static int SoundCommand(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "replace":
            {
                using var g = OpenGame(o);
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var target = AssetPath.Parse(o.Arg(2, "Sound.rpk/запись"));
                var wav = Path.GetFullPath(o.Arg(3, "звук.wav"));
                var edit = SoundEdits.Replace(g, project, target, wav);
                var (channels, rate) = SoundEdits.GameFormat(g, target);
                var data = SoundEdits.Build(g, project, edit);
                Console.WriteLine($"{target}: свой звук {edit.File} — {SoundEdits.Describe(SoundEdits.Own(project, edit), channels, rate)}; " +
                                  $"файл для игры {data.Length:N0} байт. В игре — eck playtest --project, у игроков — eck mod build.");
                return 0;
            }
            case "reset":
            {
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var target = AssetPath.Parse(o.Arg(2, "Sound.rpk/запись"));
                Console.WriteLine(SoundEdits.Reset(project, target) ? $"{target}: снова как в игре (свой звук — в backups)" : $"{target}: своего звука не было");
                return 0;
            }
            case "list":
            {
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var set = SoundEdits.Load(project);
                if (set.Sounds.Count == 0)
                    Console.WriteLine("Своих звуков в проекте нет");
                foreach (var e in set.Sounds)
                    Console.WriteLine($"{e.Path} ← {e.File} (у звука игры: {(e.Channels == 1 ? "моно" : "стерео")}, {e.Rate / 1000.0:0.#} кГц)");
                return 0;
            }
            case "build":
            {
                using var g = OpenGame(o);
                var target = AssetPath.Parse(o.Arg(2, "Sound.rpk/запись"));
                var wav = Path.GetFullPath(o.Arg(3, "звук.wav"));
                var outFile = Path.GetFullPath(o.Arg(4, "файл.wav"));
                if (SoundEdits.CannotReplace(g, target) is { } why)
                    throw new InvalidOperationException($"Звук {target} заменить нельзя: {why}");
                var own = WavAudio.Read(File.ReadAllBytes(wav));
                var (channels, rate) = SoundEdits.GameFormat(g, target);
                var data = own.WithChannels(channels).WithRate(SoundEdits.RateFor(own, rate)).ToPcm16();
                Eck.Core.IO.SafeFiles.WriteAllBytes(outFile, data);
                Console.WriteLine($"{outFile}: {SoundEdits.Describe(own, channels, rate)}, {data.Length:N0} байт");
                return 0;
            }
            default:
                throw new ArgumentException("eck sound replace | reset | list | build — см. eck help");
        }
    }

    /// <summary>eck own add | shape | place | list | remove | materials (0.9.48).</summary>
    private static int OwnCommand(Options o)
    {
        static float[] Numbers(string text) => text.Split('x', 'х', '×', '*').Select(p => float.Parse(p, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        static OwnModel Named(EckProject project, string name) => OwnModels.Load(project) is var set && (set.Find(name) ??
            set.Models.FirstOrDefault(m => m.Title.Equals(name, StringComparison.CurrentCultureIgnoreCase))) is { } m ? m : throw new ArgumentException($"Своей модели «{name}» в проекте нет");
        void Say(GameData g, EckProject project, OwnModel m)
        {
            var problems = new List<string>();
            var (file, textures) = OwnModels.Build(g, project, m, problems);
            var built = ModelBuilder.Build(file);
            Console.WriteLine($"«{m.Title}» — {m.Name}: {(m.Shape is { } s ? s.Describe() : $"{m.File}, {built.Size.X:0.#} × {built.Size.Y:0.#} × {built.Size.Z:0.#} см")}, " +
                              $"треугольников {built.TriangleCount:N0}, материалы {string.Join(", ", m.Materials.Select(x => $"{x.Slot}: {(x.Game != null ? GameMaterials.Title(x.Game) : x.Picture ?? x.Colour)}"))}, своих картинок {textures.Count}");
            foreach (var p in problems)
                Console.WriteLine("  " + p);
        }
        if (o.Positional.ElementAtOrDefault(1) == "materials")
        {
            foreach (var m in GameMaterials.All)
                Console.WriteLine($"{m.Name,-18} {m.Group,-8} {m.Title}, рисунок {m.Size:0} см");
            return 0;
        }
        using var game = OpenGame(o);
        var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "add":
            {
                var notes = new List<string>();
                var model = OwnModels.Import(game, project, Path.GetFullPath(o.Arg(2, "файл модели")), notes, o.Get("name"));
                Say(game, project, model);
                foreach (var n in notes)
                    Console.WriteLine("  " + n);
                return 0;
            }
            case "shape":
            {
                var kind = o.Arg(2, "вид формы");
                var size = ShapeSizes.Default(kind);
                if (o.Get("size") is { } text && Numbers(text) is { Length: 3 } whd)
                    size = size with { Width = whd[0], Height = whd[1], Depth = whd[2] };
                if (o.Get("steps") is { } steps)
                    size = size with { Steps = int.Parse(steps, CultureInfo.InvariantCulture) };
                if (o.Get("opening") is { } hole && Numbers(hole) is { Length: 2 or 3 } wh)
                    size = size with { Opening = wh[0], OpeningHeight = wh[1], OpeningFrom = wh.Length > 2 ? wh[2] : 0 };
                if (o.Has("round"))
                    size = size with { Round = true };
                foreach (var name in new[] { o.Get("material"), o.Get("top") }.OfType<string>())
                    if (GameMaterials.Find(game, name) == null)
                        throw new ArgumentException($"Материала «{name}» в игре нет — список: eck own materials");
                Say(game, project, OwnModels.AddShape(game, project, size, o.Get("material"), o.Get("top"), o.Get("name")));
                return 0;
            }
            case "set":
            {
                var model = Named(project, o.Arg(2, "имя модели"));
                if (o.Get("mass") is { } kg)
                {
                    float mass = float.Parse(kg, NumberStyles.Float, CultureInfo.InvariantCulture);
                    if (mass <= 0)
                    {
                        var built = ModelBuilder.Build(OwnModels.Build(game, project, model).File);
                        mass = OwnModels.UsualMass(model, built.Size);
                    }
                    model.Mass = mass;
                }
                else if (o.Has("still"))
                    model.Mass = null;
                if (o.Has("solid") || o.Has("ghost"))
                    model.Solid = !o.Has("ghost");
                OwnModels.Update(project, model);
                Console.WriteLine($"«{model.Title}»: {(model.Mass is { } m ? $"подвижная, {m:0.##} кг" : "стоит на месте")}, {(model.Solid ? "твёрдая" : "сквозь неё можно пройти")}");
                return 0;
            }
            case "place":
            {
                var model = Named(project, o.Arg(2, "имя модели"));
                var level = o.Get("level") is { } l ? new AssetPath("Resource.rpk", l.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? l : l + ".rfc") : StartRoomLevel.ProjectSource;
                var at = (o.Get("at") ?? throw new ArgumentException("Нужно --at x,y,z")).Split(',').Select(v => float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                if (at.Length != 3)
                    throw new ArgumentException("--at — три числа через запятую: x,y,z (см)");
                float turn = o.Get("turn") is { } d ? float.Parse(d, NumberStyles.Float, CultureInfo.InvariantCulture) : 0;
                var bytes = project.FindLevel(level) is { } entry ? File.ReadAllBytes(project.LevelPath(entry))
                    : StartRoomLevel.IsProjectSource(level) ? StartRoomLevel.EditableFile(game, LevelObjects.Globals.Load(game)) : game.Read(level);
                var doc = new LevelDocument(level, bytes);
                doc.AddPlacement(model.Name, Matrix4x4.CreateRotationY(turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(at[0], at[1], at[2]));
                project.SaveLevel(level, doc.Write(), (project.FindLevel(level)?.Edits ?? 0) + 1);
                Console.WriteLine($"«{model.Title}» поставлена в {level.Entry} в ({at[0]:0.#}, {at[1]:0.#}, {at[2]:0.#}), поворот {turn:0.#}°. В игре — eck playtest --project" +
                                  (StartRoomLevel.IsProjectSource(level) ? " --start-room" : ""));
                return 0;
            }
            case "list":
            {
                var set = OwnModels.Load(project);
                if (set.Models.Count == 0)
                    Console.WriteLine("Своих моделей в проекте нет");
                foreach (var m in set.Models)
                    Say(game, project, m);
                return 0;
            }
            case "remove":
            {
                var model = Named(project, o.Arg(2, "имя модели"));
                OwnModels.Remove(project, model.Name);
                Console.WriteLine($"«{model.Title}» убрана из проекта, файлы — в backups");
                return 0;
            }
            default:
                throw new ArgumentException("eck own add | shape | set | place | list | remove | materials — см. eck help");
        }
    }

    private static int Texture(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "replace":
            {
                using var g = OpenGame(o);
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var target = AssetPath.Parse(o.Arg(2, "Пакет.rpk/запись"));
                var image = Path.GetFullPath(o.Arg(3, "картинка"));
                var edit = TextureEdits.Replace(g, project, target, image);
                var (_, pw, ph) = TextureEdits.Picture(project, edit);
                var data = TextureEdits.Build(g, project, edit);
                Console.WriteLine($"{target}: своя картинка {edit.Image} — {TextureEdits.Describe(RfiTexture.Parse(g.Read(target)), pw, ph)}; " +
                                  $"файл для игры {data.Length:N0} байт. В игре — eck playtest --project, у игроков — eck mod build.");
                return 0;
            }
            case "reset":
            {
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var target = AssetPath.Parse(o.Arg(2, "Пакет.rpk/запись"));
                Console.WriteLine(TextureEdits.Reset(project, target) ? $"{target}: снова как в игре (картинка — в backups)" : $"{target}: своей картинки не было");
                return 0;
            }
            case "list":
            {
                var project = EckProject.Load(o.Get("project") ?? throw new ArgumentException("Нужен --project <папка проекта>"));
                var set = TextureEdits.Load(project);
                if (set.Textures.Count == 0)
                    Console.WriteLine("Своих текстур в проекте нет");
                foreach (var e in set.Textures)
                    Console.WriteLine($"{e.Path} ← {e.Image} ({e.Width} × {e.Height})");
                return 0;
            }
            case "build":
            {
                using var g = OpenGame(o);
                var target = AssetPath.Parse(o.Arg(2, "Пакет.rpk/запись"));
                var image = Path.GetFullPath(o.Arg(3, "картинка"));
                var outFile = Path.GetFullPath(o.Arg(4, "файл.rfi"));
                if (TextureEdits.CannotReplace(g, target) is { } why)
                    throw new InvalidOperationException($"{target} заменить нельзя: {why}");
                var gameTex = RfiTexture.Parse(g.Read(target));
                var (rgba, w, h) = ImageOps.Load(File.ReadAllBytes(image));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var data = RfiWriter.Like(gameTex, rgba, w, h);
                Eck.Core.IO.SafeFiles.WriteAllBytes(outFile, data);
                Console.WriteLine($"{outFile}: {TextureEdits.Describe(gameTex, w, h)}, {data.Length:N0} байт за {sw.ElapsedMilliseconds} мс");
                return 0;
            }
        }
        var path = AssetPath.Parse(o.Arg(1, "текстура"));
        var file = Path.GetFullPath(o.Arg(2, "файл"));
        int level = int.Parse(o.Get("level") ?? "0");
        using var game = OpenGame(o);
        var tex = game.ReadTexture(path);
        Eck.Core.IO.SafeFiles.WriteAllBytes(file, TextureExport.ToPng(tex, level));
        Console.WriteLine($"{file}: {tex.Width}×{tex.Height}, {RfiFormats.Describe(tex.Format)}{(tex.FormatGuessed ? " (формат угадан)" : "")}, " +
                          $"мип-уровней {tex.MipCount}, слово формата {tex.Header.FormatWord:X8}{(tex.Header.IsRle ? ", RLE" : "")}");
        return 0;
    }

    private static int Font(Options o)
    {
        var folder = Path.GetFullPath(o.Arg(1, "папка игры"));
        var file = Path.GetFullPath(o.Arg(2, "файл.ttf"));
        var font = Eck.Core.Fonts.GameFontSource.FromGameFolder(folder);
        if (font == null)
            return Fail($"в {folder} нет шрифта игры (ни в Exanima.exe, ни fontbase24r.rfi в Resource.rpk)");
        var ttf = font.ToTrueType("Exanima ECK");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Eck.Core.IO.SafeFiles.WriteAllBytes(file, ttf);
        Console.WriteLine($"{file}: клетка {font.CellWidth}×{font.CellHeight}, кодовая страница {font.CodePage}, знаков {font.Glyphs.Count} " +
                          $"(сглаженных {font.Glyphs.Count(g => g.Smooth)}), {ttf.Length} байт");
        if (!font.HasCyrillic)
            Console.WriteLine("Русских букв нет: это шрифт игры без русификатора, редактор такой шрифт не берёт.");
        return 0;
    }

    /// <summary>The plugins folder: --plugins, else userdata/plugins of the kit (dist\ECK\cli\eck.exe → dist\ECK\userdata).</summary>
    private static string PluginsFolder(Options o)
    {
        if (o.Get("plugins") is { } given)
            return Path.GetFullPath(given);
        var exe = AppContext.BaseDirectory;
        foreach (var dir in new[] { Path.Combine(exe, "..", "userdata", "plugins"), Path.Combine(exe, "userdata", "plugins") })
        {
            if (Directory.Exists(dir))
                return Path.GetFullPath(dir);
        }
        return Path.GetFullPath(Path.Combine(exe, "..", "userdata", "plugins"));
    }

    private static int Script(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "check":
            {
                var text = o.Arg(2, "скрипт");
                var problems = ScriptCheck.Check(text);
                if (problems.Count == 0)
                {
                    Console.WriteLine($"Скрипт в порядке: знаки, скобки и имена функций; операторов {ScriptBlocks.Statements(text).Count}.");
                    return 0;
                }
                foreach (var p in problems)
                    Console.WriteLine((p.Level == ScriptProblemLevel.Error ? "ошибка: " : "внимание: ") + p.Text);
                return problems.Any(p => p.Level == ScriptProblemLevel.Error) ? 1 : 0;
            }
            case "blocks":
            {
                var host = PluginHost.Load(PluginsFolder(o), KitInfo.Version);
                var extra = host.ScriptBlocks.Select(c => c.Item).ToList();
                if (o.Positional.ElementAtOrDefault(2) is { } script)
                {
                    var blocks = ScriptBlocks.Split(script, extra);
                    for (int i = 0; i < blocks.Count; i++)
                    {
                        var b = blocks[i];
                        Console.WriteLine($"{i + 1}. {b.Type.Title}{(b.Type.Source != null ? $" (плагин «{b.Type.Source}»)" : "")}" +
                                          (b.Values.Count > 0 ? ": " + string.Join(", ", b.Type.Params.Select(p => $"{p.Title} = {b.Values[p.Name]}")) : ""));
                    }
                    var back = ScriptBlocks.Build(blocks);
                    Console.WriteLine(back.Script == script.Trim() ? "Собирается обратно в тот же текст." : $"Собирается в: {back.Script}");
                    return 0;
                }
                foreach (var t in ScriptBlocks.BuiltIn.Concat(extra))
                    Console.WriteLine($"{(t.IsCondition ? "условие " : "действие")} {t.Id,-16} {t.Title}{(t.Source != null ? $" (плагин «{t.Source}»)" : "")} — {t.Status}" +
                                      (t.Params.Count > 0 ? $"; параметры: {string.Join(", ", t.Params.Select(p => p.Title))}" : ""));
                return 0;
            }
            case "list":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var scripts = ProjectScripts.List(project);
                if (scripts.Count == 0)
                    Console.WriteLine($"В проекте «{project.Name}» скриптов нет (папка {ProjectScripts.Folder}).");
                foreach (var s in scripts)
                {
                    var uses = ProjectScripts.Uses(project, s.Text);
                    var problems = ScriptCheck.Check(s.Text);
                    Console.WriteLine($"{s.Name}: {s.Text}");
                    Console.WriteLine("  " + (uses.Count == 0 ? "в триггерах уровней проекта не стоит"
                        : "стоит: " + string.Join(", ", uses.Select(u => $"{u.Level} «{u.Trigger}»"))) +
                        (problems.Count > 0 ? "; " + ScriptCheck.Describe(problems) : ""));
                }
                return 0;
            }
            case "save":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var name = o.Arg(3, "имя");
                var text = o.Arg(4, "скрипт");
                var problems = ScriptCheck.Check(text);
                if (problems.Any(p => p.Level == ScriptProblemLevel.Error))
                    return Fail("скрипт не сохранён: " + ScriptCheck.Describe(problems));
                var s = ProjectScripts.Save(project, name, text);
                Console.WriteLine($"Скрипт «{s.Name}» сохранён: {s.Path}" + (problems.Count > 0 ? $"\nвнимание: {ScriptCheck.Describe(problems)}" : ""));
                return 0;
            }
            case "remove":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var name = o.Arg(3, "имя");
                if (!ProjectScripts.Remove(project, name))
                    return Fail($"скрипта «{name}» в проекте нет");
                Console.WriteLine($"Скрипт «{name}» убран (копия — в backups\\{ProjectScripts.Folder}).");
                return 0;
            }
            default:
                return Fail("eck script [check|blocks|list|save|remove] — справка: eck help");
        }
    }

    private static int Plugins(Options o)
    {
        var folder = PluginsFolder(o);
        var host = PluginHost.Load(folder, KitInfo.Version);
        GameData? game = null;
        PluginContext Context(PluginState plugin, PluginLevel? level = null) => new()
        {
            Game = game, PluginFolder = plugin.Folder, Log = line => Console.Error.WriteLine($"[{plugin.Title}] {line}"),
            ShowText = (title, text) => Console.WriteLine($"== {title} ==\n{text}"), Level = level,
            ProjectFolder = o.Get("project") is { } pf ? Path.GetFullPath(pf) : null,
        };
        T Find<T>(List<Contribution<T>> list, string title, Func<T, string> name, string what) =>
            list.FirstOrDefault(c => string.Equals(name(c.Item), title, StringComparison.OrdinalIgnoreCase)) is { } c ? c.Item
                : throw new ArgumentException($"{what} «{title}» нет. Есть: {string.Join(", ", list.Select(x => "«" + name(x.Item) + "»"))}");
        PluginState Owner<T>(List<Contribution<T>> list, T item) => list.First(c => ReferenceEquals(c.Item, item)).Plugin;
        try
        {
            switch (o.Positional.ElementAtOrDefault(1))
            {
                case null:
                    Console.WriteLine($"Папка плагинов: {folder}{(Directory.Exists(folder) ? "" : " (её нет)")}; API плагинов {PluginApi.Version}, комплект {KitInfo.Version}");
                    foreach (var p in host.Plugins)
                    {
                        string state = p.Status switch
                        {
                            PluginStatus.Loaded => "загружен", PluginStatus.Skipped => "пропущен", PluginStatus.Failed => "ошибка",
                            PluginStatus.Off => "выключен", _ => "?",
                        };
                        Console.WriteLine($"  {p.Title} [{p.Manifest?.Id ?? Path.GetFileName(p.Folder)}] — {state}" +
                                          (p.Status == PluginStatus.Loaded ? $": {p.Contributes}" : $": {p.Reason}"));
                    }
                    foreach (var t in host.Tools)
                        Console.WriteLine($"  инструмент «{t.Item.Title}» ({t.Plugin.Title})");
                    foreach (var e in host.Exporters)
                        Console.WriteLine($"  экспорт «{e.Item.Title}» ({e.Plugin.Title})");
                    foreach (var i in host.Importers)
                        Console.WriteLine($"  импорт «{i.Item.Title}» ({i.Plugin.Title}): {string.Join(", ", i.Item.Extensions)}");
                    foreach (var k in host.AssetKinds)
                        Console.WriteLine($"  вид ресурса «{k.Item.Title}» ({k.Plugin.Title}): {string.Join(", ", k.Item.Extensions)}");
                    foreach (var e in host.Editors)
                        Console.WriteLine($"  окно «{e.Item.Title}» ({e.Plugin.Title}) — только в редакторе");
                    return host.Plugins.Any(p => p.Status is PluginStatus.Failed) ? 2 : 0;
                case "run":
                {
                    var tool = Find(host.Tools, o.Arg(2, "инструмент"), t => t.Title, "Инструмента");
                    try
                    {
                        game = OpenGame(o);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException)
                    {
                        Console.Error.WriteLine($"Игра не открыта: {ex.Message}");
                    }
                    // API 2: a level for the tool to change; what it changed goes into the project
                    LevelDocument? doc = null;
                    EckProject? project = o.Get("project") is { } dir ? EckProject.Load(Path.GetFullPath(dir)) : null;
                    PluginLevel? level = null;
                    if (o.Get("level") is { } levelName)
                    {
                        if (game == null)
                            return Fail("Для --level нужна игра (--game или ECK_GAME_DIR)");
                        doc = PluginLevels.Open(game, project, levelName, out var from);
                        level = new PluginLevel(doc, PluginLevels.Records(doc, o.Get("select")));
                        Console.WriteLine($"Уровень {doc.Source} ({from}), выбрано записей: {level.Selection.Count}");
                    }
                    tool.Run(Context(Owner(host.Tools, tool), level));
                    if (doc != null)
                    {
                        Console.WriteLine(PluginLevels.Finish(doc, project, out bool saved));
                        return doc.Dirty && !saved ? 3 : 0;
                    }
                    return 0;
                }
                case "export":
                {
                    var exporter = Find(host.Exporters, o.Arg(2, "экспорт"), e => e.Title, "Экспорта");
                    var path = AssetPath.Parse(o.Arg(3, "ресурс"));
                    var file = Path.GetFullPath(o.Arg(4, "файл"));
                    game = OpenGame(o);
                    var kind = game.DetectKind(path);
                    if (!exporter.Accepts(path, kind))
                        return Fail($"«{exporter.Title}» не берёт {path}");
                    var data = exporter.Export(Context(Owner(host.Exporters, exporter)), path);
                    Eck.Core.IO.SafeFiles.WriteAllBytes(file, data);
                    Console.WriteLine($"{file}: {data.Length} байт");
                    return 0;
                }
                case "import":
                {
                    var importer = Find(host.Importers, o.Arg(2, "импорт"), i => i.Title, "Импорта");
                    var source = Path.GetFullPath(o.Arg(3, "файл"));
                    var target = Path.GetFullPath(o.Arg(4, "куда"));
                    var made = importer.Import(Context(Owner(host.Importers, importer)), source);
                    // a folder: the importer's own file name in it
                    if (Directory.Exists(target))
                        target = Path.Combine(target, Path.GetFileName(made.FileName));
                    Eck.Core.IO.SafeFiles.WriteAllBytes(target, made.Data);
                    Console.WriteLine($"{target}: {made.Data.Length} байт" + (made.Note != null ? $" — {made.Note}" : ""));
                    return 0;
                }
                default:
                    return Fail("eck plugins [run|export|import] — справка: eck help");
            }
        }
        catch (Exception ex) when (ex is not (ArgumentException or IOException))
        {
            // a plugin's own code failed
            return Fail($"плагин: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            game?.Dispose();
        }
    }

    /// <summary>«eck usage»: who uses a model or a sound (ТЗ §12.1, поиск зависимостей).</summary>
    private static int UsageOf(Options o)
    {
        var path = AssetPath.Parse(o.Arg(1, "ресурс"));
        using var game = OpenGame(o);
        var usage = AssetUsage.Build(game);
        if (path.PackageStem.Equals("Sound", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine(usage.SoundText(path));
        else if (path.PackageStem.Equals("Objects", StringComparison.OrdinalIgnoreCase) || path.PackageStem.Equals("Objlib", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine(usage.ModelText(path));
        else
            return Fail($"{path}: поиск — для моделей Objects.rpk и Objlib.rpk и звуков Sound.rpk (текстура — «в каких материалах» в редакторе)");
        Console.WriteLine($"(уровней {usage.Levels}, хранилищ {usage.Storages}, существ {usage.Creatures})");
        return 0;
    }

    private static int Validate(Options o)
    {
        using var game = OpenGame(o);
        var sw = Stopwatch.StartNew();
        var r = GameValidator.Run(game, o.Has("roundtrip"), new Progress<string>(p => Console.Error.WriteLine("  " + p)));
        Console.WriteLine($"Модели RFC:  {r.Models} (ошибок {r.ModelFailures}), узлов-сеток {r.Meshes}" +
                          (o.Has("roundtrip") ? $", запись≠оригинал: {r.RoundTripMismatches}" : ""));
        Console.WriteLine($"Текстуры RFI: {r.Textures} (ошибок {r.TextureFailures}, формат угадан у {r.TexturesGuessed})");
        Console.WriteLine($"Звуки WAV:   {r.Sounds} (ошибок {r.SoundFailures})");
        Console.WriteLine($"Земля RFT:   {r.Terrains} (ошибок {r.TerrainFailures})");
        Console.WriteLine($"Материалы библиотек: {r.Materials}");
        Console.WriteLine($"Записи пакетов: {r.Entries} в {r.Packages} пакетах (не читаются: {r.EntryFailures}), прочитано {r.Megabytes:F0} МБ");
        foreach (var p in r.Problems)
            Console.WriteLine("  " + p);
        Console.WriteLine($"Итого: {r.Summary}");
        Console.WriteLine($"Время: {sw.Elapsed.TotalSeconds:F1} с");
        return r.Failures == 0 ? 0 : 2;
    }

    private static int Project(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "new":
            {
                var dir = Path.GetFullPath(o.Arg(2, "папка"));
                var name = o.Arg(3, "название");
                GameInstall? install = null;
                try
                {
                    using var game = OpenGame(o);
                    install = game.Install;
                }
                catch (IOException ex)
                {
                    Console.Error.WriteLine("Игра не найдена, проект создаётся без неё: " + ex.Message);
                }
                var p = EckProject.Create(dir, name, install);
                p.CreateScene("Сцена 1");
                Console.WriteLine($"Создан проект «{p.Name}»: {p.FilePath}");
                return 0;
            }
            case "info":
            {
                var p = EckProject.Load(o.Arg(2, "папка"));
                Console.WriteLine($"Проект «{p.Name}» ({p.FilePath})");
                Console.WriteLine($"Создан {p.CreatedUtc.ToLocalTime():g}, изменён {p.ModifiedUtc.ToLocalTime():g}, комплект {p.KitVersion}");
                Console.WriteLine($"Игра: {p.Game?.Path ?? "не указана"} {p.Game?.Version}");
                foreach (var s in p.Scenes)
                {
                    var scene = SceneDocument.Load(p.ScenePath(s));
                    Console.WriteLine($"  сцена {s}: «{scene.Name}», объектов {scene.Objects.Count}");
                }
                return 0;
            }
            case "check":
            {
                var dir = o.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("Нужно: eck project check <папка>");
                var p = EckProject.Load(dir);
                using var game = OpenGame(o);
                var r = ProjectCheck.Run(game, p);
                foreach (var i in r.Ordered)
                    Console.WriteLine(i.ToString());
                Console.WriteLine(r.Summary);
                p.Note($"Проверка проекта: {r.Summary}");
                return r.Ok ? 0 : 1;
            }
            case "snapshot":
            {
                var p = EckProject.Load(o.Arg(2, "папка"));
                var s = ProjectSnapshots.Take(p, string.Join(' ', o.Positional.Skip(3)));
                Console.WriteLine($"Снимок: {s.Title}");
                Console.WriteLine(s.File);
                return 0;
            }
            case "snapshots":
            {
                var p = EckProject.Load(o.Arg(2, "папка"));
                var all = ProjectSnapshots.List(p);
                if (all.Count == 0)
                    Console.WriteLine("Снимков нет.");
                for (int i = 0; i < all.Count; i++)
                    Console.WriteLine($"{i + 1,3}. {all[i].Title} — {all[i].Name}");
                return 0;
            }
            case "diff":
            {
                var p = EckProject.Load(o.Arg(2, "папка"));
                var s = ProjectSnapshots.Find(p, o.Arg(3, "снимок"));
                var changes = ProjectSnapshots.Compare(p, s);
                Console.WriteLine($"Со снимка {s.Title} изменено файлов: {changes.Count}");
                foreach (var c in changes)
                    Console.WriteLine("  " + c.Text);
                return 0;
            }
            case "restore":
            {
                var p = EckProject.Load(o.Arg(2, "папка"));
                var s = ProjectSnapshots.Find(p, o.Arg(3, "снимок"));
                var before = ProjectSnapshots.Restore(p, s);
                Console.WriteLine($"Проект возвращён к снимку {s.Title}.");
                Console.WriteLine($"Прежнее состояние — снимок {before.Title}: {before.Name}");
                return 0;
            }
            default:
                return Fail("Нужно: eck project new | info | check | snapshot | snapshots | diff | restore <папка> …");
        }
    }

    private static PowerDomain DomainArg(string text) => text.Trim().ToLowerInvariant() switch
    {
        "mind" or "разум" or "1" => PowerDomain.Mind,
        "force" or "сила" or "2" => PowerDomain.Force,
        "energy" or "энергия" or "4" => PowerDomain.Energy,
        "displace" or "displacement" or "перемещение" or "6" => PowerDomain.Displace,
        _ => throw new ArgumentException($"Домен «{text}» не понят: mind | force | energy | displace"),
    };

    private static int Powers(Options o)
    {
        var ru = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        string Pct(float v) => (v * 100).ToString("0.#", ru) + " %";
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case null:
            {
                using var game = OpenGame(o);
                var costs = PowerCatalog.ReadCosts(File.ReadAllBytes(Path.Combine(game.Install.Directory, GameInstall.ExeName)));
                foreach (var d in PowerKey.FileDomains)
                {
                    var tree = PowerEdits.GameTree(game, d);
                    Console.WriteLine($"{PowerKey.DomainName(d)} ({PowerKey.FileName(d)}): узлов {tree.Nodes.Count}, " +
                                      $"игра применяет {tree.Nodes.Count(n => PowerCatalog.Find(n.Key) != null)}");
                    foreach (var p in PowerCatalog.Of(d))
                        Console.WriteLine($"  {p.Identity,6:X}  {p.Title,-44} {PowerKey.BindingName(p.Key.Binding),-13} " +
                                          $"{(costs != null ? Pct(costs[p.Identity]) : "?"),7}{(p.Npc ? "  NPC" : "")}{(p.InTree ? "" : "  (нет в дереве игры)")}");
                }
                if (costs == null)
                    Console.WriteLine("Стоимость не прочитана: Exanima.exe не сборки V 0.9.5.2g");
                return 0;
            }
            case "show":
            {
                using var game = OpenGame(o);
                var d = DomainArg(o.Arg(2, "домен"));
                var project = o.Get("project") is { } dir ? EckProject.Load(dir) : null;
                var tree = (project != null ? PowerEdits.ProjectTree(project, d) : null) ?? PowerEdits.GameTree(game, d);
                Console.WriteLine($"{PowerKey.DomainName(d)}: {(project != null && PowerEdits.ProjectTree(project, d) != null ? "правка проекта" : "как в игре")}, " +
                                  $"узлов {tree.Nodes.Count}, строк {tree.Strings.Count}, кодировка {tree.TextCodePage}");
                for (int i = 0; i < tree.Nodes.Count; i++)
                {
                    var n = tree.Nodes[i];
                    var p = PowerCatalog.Find(n.Key);
                    Console.WriteLine($"  {i + 1,2}. {n.Key}  {tree.NameOf(n),-22} {PowerKey.BindingName(n.Key.Binding),-13} " +
                                      $"техника {n.Key.Technique}  ({n.X,7:0.##}, {n.Y,7:0.##})  " +
                                      (p != null ? $"→ {p.Russian}" : "× не применяется") +
                                      (n.Links.Count > 0 ? "  требует: " + string.Join(", ", n.Links.Select(l => l.Target != null ? tree.NameOf(l.Target) : $"#{l.RawTarget}")) : ""));
                }
                foreach (var pr in tree.Problems(d))
                    Console.WriteLine((pr.Fatal ? "  ОШИБКА: " : "  замечание: ") + pr.Text);
                return 0;
            }
            case "check":
            {
                var file = o.Arg(2, "файл.pwr");
                var tree = PowerTree.Parse(File.ReadAllBytes(file));
                PowerDomain? d = o.Positional.ElementAtOrDefault(3) is { } ds ? DomainArg(ds) : null;
                var problems = tree.Problems(d);
                Console.WriteLine($"{file}: узлов {tree.Nodes.Count}, строк {tree.Strings.Count}, кодировка {tree.TextCodePage}; " +
                                  (problems.Count == 0 ? "ошибок нет" : $"ошибок {problems.Count(p => p.Fatal)}, замечаний {problems.Count(p => !p.Fatal)}"));
                foreach (var pr in problems)
                    Console.WriteLine((pr.Fatal ? "  ОШИБКА: " : "  замечание: ") + pr.Text);
                return problems.Any(p => p.Fatal) ? 2 : 0;
            }
            case "cost":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var which = o.Arg(3, "сила");
                var power = (uint.TryParse(which, System.Globalization.NumberStyles.HexNumber, null, out var id) ? PowerCatalog.Find(id) : null)
                            ?? PowerCatalog.All.FirstOrDefault(p => string.Equals(p.English, which, StringComparison.OrdinalIgnoreCase)
                                                                    || string.Equals(p.Russian, which, StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException($"Силы «{which}» нет в таблицах игры (eck powers — список)");
                var text = o.Arg(4, "% или game");
                float? cost = text.Equals("game", StringComparison.OrdinalIgnoreCase) ? null
                    : float.Parse(text.TrimEnd('%', ' ').Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) / 100f;
                var costs = PowerEdits.LoadCosts(project);
                costs.Set(power.Identity, cost);
                PowerEdits.SaveCosts(project, costs);
                Console.WriteLine($"{power.Title}: {Pct(costs.Get(power.Identity) ?? power.Cost)} фокуса (в игре {Pct(power.Cost)}); " +
                                  $"правок стоимости в проекте: {costs.Costs.Count}. Действует в тестовой копии (eck playtest --project).");
                return 0;
            }
            default:
                return Fail("eck powers [show|check|cost] — справка: eck help");
        }
    }

    private static int Physics(Options o)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string Mass(float m) => !float.IsFinite(m) ? "неподвижно" : m >= 1 ? m.ToString("0.###", inv) + " кг" : (m * 1000).ToString("0.#", inv) + " г";
        string V(System.Numerics.Vector3 v) => $"({v.X.ToString("0.##", inv)}, {v.Y.ToString("0.##", inv)}, {v.Z.ToString("0.##", inv)})";
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "show":
            {
                using var game = OpenGame(o);
                var path = AssetPath.Parse(o.Arg(2, "Пакет.rpk/модель"));
                var project = o.Get("project") is { } dir ? EckProject.Load(dir) : null;
                var edit = project != null ? PhysicsEdits.Load(project).Find(path) : null;
                var problems = new List<string>();
                var (model, bodies, codes) = PhysicsEdits.Apply(game.Read(path), edit, problems);
                var source = RfcReader.Parse(game.Read(path));
                Console.WriteLine($"{path}: тел {model.Parts.Count}{(edit != null ? $" (правка проекта: {PhysicsEdits.Describe(edit)})" : "")}, " +
                                  $"материалов в файле {model.Materials.Count}");
                foreach (var part in model.Parts)
                {
                    var b = bodies[part.Index];
                    int pins = b.Links.Count(l => l.IsPin), ropes = b.Links.Count - pins, slides = b.Links.Count(l => l.Slides);
                    Console.WriteLine($"  {part.Index + 1}. {part.NodeName}: масса {Mass(b.Mass)}{(b.InverseMass != part.Body.InverseMass ? $" (в игре {Mass(part.Body.Mass)})" : "")}, " +
                                      (PhysicsVolume.Of(source, part) is { } space ? $"объём {space.Litres.ToString("0.##", inv)} л{(space.Closed ? "" : "?")}, плотность {PhysicsVolume.Density(b.Mass, space.Litres).ToString("0", inv)} кг/м³, " : "") +
                                      $"центр масс {V(b.CentreOfMass)}, доли частиц {string.Join("/", Enumerable.Range(0, 4).Select(i => (b.Share(i) * 100).ToString("0", inv)))} %, " +
                                      $"шаров {b.Spheres.Count}" + (b.Spheres.Count > 0 ? $" (r {b.Spheres.Min(x => x.Radius).ToString("0.#", inv)}–{b.Spheres.Max(x => x.Radius).ToString("0.#", inv)} см)" : "") +
                                      (b.Links.Count > 0 ? $", связи: шарниров {pins}, тросов {ropes}" + (slides > 0 ? $", по оси {slides}" : "") : ", связей нет") +
                                      $", флаги 0x{b.Flags:X8}");
                    for (int i = 0; i < b.Links.Count; i++)
                    {
                        var l = b.Links[i];
                        var g = b.OriginalLink(i);
                        string N(float x) => x.ToString("0.###", inv);
                        Console.WriteLine($"     связь {i + 1}: {l.KindText}" + (l.IsRope ? $", длина {N(l.MaxDistance)} см" + (l.MaxDistance != g.MaxDistance ? $" (в игре {N(g.MaxDistance)})" : "") +
                                                                                $" (не короче {N(b.MinRope(i))})" : "") +
                                          $", сила {N(l.Strength)}" + (l.Strength != g.Strength ? $" (в игре {N(g.Strength)})" : "") +
                                          $", мягкость {N(l.Softness)}" + (l.Softness != g.Softness ? $" (в игре {N(g.Softness)})" : ""));
                    }
                }
                foreach (var slot in model.Materials)
                {
                    var code = codes[slot.Index];
                    Console.WriteLine($"  материал {slot.Index + 1}. {slot.Name}: {PhysicsMaterials.Of(code).Title}" +
                                      (code != slot.Code ? $" (в игре {PhysicsMaterials.Of(slot.Code).Title})" : ""));
                }
                foreach (var pr in problems)
                    Console.WriteLine("  замечание: " + pr);
                if (!model.HasBody)
                    Console.WriteLine("  физического тела нет — модель неподвижна");
                return 0;
            }
            case "world":
            {
                // the numbers of the whole physics in the test copy (0.9.49)
                var project = EckProject.Load(o.Arg(2, "проект"));
                var w = o.Has("reset") ? new WorldPhysics() : WorldPhysics.Load(project);
                float? Number(string key, float? now) => o.Get(key) is not { } text ? now : text == "game" ? null : float.Parse(text.Replace(',', '.'), inv);
                (w.Gravity, w.Resistance, w.Friction) = (Number("gravity", w.Gravity), Number("resistance", w.Resistance), Number("friction", w.Friction));
                WorldPhysics.Save(project, w);
                Console.WriteLine($"Физика мира проекта «{project.Name}»: {WorldPhysics.Describe(w)}" + (w.IsEmpty ? "" : " — в тестовой копии и в моде, сборка V 0.9.5.2g") +
                                  $". В игре: тяжесть {WorldPhysics.Game.Gravity:0.##} м/с², сопротивление {WorldPhysics.Game.Resistance:0.#} %, трение {WorldPhysics.Game.Friction:0.##}");
                return 0;
            }
            case "mass":
            case "density":
            case "material":
            {
                using var game = OpenGame(o);
                var project = EckProject.Load(o.Arg(2, "проект"));
                var path = AssetPath.Parse(o.Arg(3, "Пакет.rpk/модель"));
                var set = PhysicsEdits.Load(project);
                var (model, bodies, codes) = PhysicsEdits.Apply(game.Read(path), set.Find(path));
                bool dense = o.Positional[1] == "density", ofBody = dense || o.Positional[1] == "mass";
                var which = o.Arg(4, ofBody ? "тело" : "материал");
                var value = o.Arg(5, dense ? "кг/м³ или game" : ofBody ? "кг или game" : "код или game");
                bool game_ = value.Equals("game", StringComparison.OrdinalIgnoreCase);
                if (ofBody)
                {
                    var part = (int.TryParse(which, out var n) && n >= 1 && n <= model.Parts.Count ? model.Parts[n - 1] : null)
                               ?? model.Parts.FirstOrDefault(p => string.Equals(p.NodeName, which, StringComparison.OrdinalIgnoreCase))
                               ?? throw new ArgumentException($"Тела «{which}» у модели нет (eck physics show {path} — список)");
                    var body = bodies[part.Index].Clone();
                    float number = game_ ? part.Body.Mass : float.Parse(value.Replace(',', '.'), inv);
                    if (dense && !game_)
                    {
                        // the game knows the mass only: density × the volume of the part's mesh
                        var volume = PhysicsVolume.Of(RfcReader.Parse(game.Read(path)), part) ?? throw new ArgumentException($"У тела «{part.NodeName}» нет объёма — задайте массу");
                        number = PhysicsVolume.Mass(number, volume.Litres);
                        Console.WriteLine($"Объём части {volume.Litres:0.###} л{(volume.Closed ? "" : " (сетка не замкнута, примерно)")}");
                    }
                    body.SetMass(number);
                    set.SetBody(path, part, body);
                    PhysicsEdits.Save(project, set);
                    Console.WriteLine($"{path}, тело {part.Index + 1} «{part.NodeName}»: масса {Mass(body.Mass)} (в игре {Mass(part.Body.Mass)}); " +
                                      $"изменено моделей в проекте: {set.Models.Count}. Действует в тестовой копии и в моде.");
                }
                else
                {
                    var slot = (int.TryParse(which, out var n) && n >= 1 && n <= model.Materials.Count ? model.Materials[n - 1] : null)
                               ?? model.Materials.FirstOrDefault(m => string.Equals(m.Name, which, StringComparison.OrdinalIgnoreCase))
                               ?? throw new ArgumentException($"Материала «{which}» в файле модели нет (eck physics show {path} — список)");
                    var code = game_ ? slot.Code : value;
                    set.SetCode(path, slot, code);
                    PhysicsEdits.Save(project, set);
                    Console.WriteLine($"{path}, материал «{slot.Name}»: {PhysicsMaterials.Of(code).Title} (в игре {PhysicsMaterials.Of(slot.Code).Title}); " +
                                      $"изменено моделей в проекте: {set.Models.Count}.");
                }
                return 0;
            }
            case "link":
            {
                using var game = OpenGame(o);
                var project = EckProject.Load(o.Arg(2, "проект"));
                var path = AssetPath.Parse(o.Arg(3, "Пакет.rpk/модель"));
                var set = PhysicsEdits.Load(project);
                var (model, bodies, _) = PhysicsEdits.Apply(game.Read(path), set.Find(path));
                var which = o.Arg(4, "тело");
                var part = (int.TryParse(which, out var n) && n >= 1 && n <= model.Parts.Count ? model.Parts[n - 1] : null)
                           ?? model.Parts.FirstOrDefault(p => string.Equals(p.NodeName, which, StringComparison.OrdinalIgnoreCase))
                           ?? throw new ArgumentException($"Тела «{which}» у модели нет (eck physics show {path} — список)");
                var body = bodies[part.Index].Clone();
                if (!int.TryParse(o.Arg(5, "связь"), out var k) || k < 1 || k > body.Links.Count)
                    throw new ArgumentException($"Связи «{o.Positional[5]}» у тела нет: их {body.Links.Count} (eck physics show {path})");
                float? Num(string key) => o.Get(key) is { } v ? float.Parse(v.Replace(',', '.'), inv) : null;
                if (o.Positional.ElementAtOrDefault(6) is { } back && back.Equals("game", StringComparison.OrdinalIgnoreCase))
                    body.ResetLinks(k - 1);
                else if (Num("length") is null && Num("strength") is null && Num("softness") is null)
                    throw new ArgumentException("Нужно --length, --strength, --softness или game");
                else
                    body.SetLink(k - 1, Num("length"), Num("strength"), Num("softness"));
                set.SetBody(path, part, body);
                PhysicsEdits.Save(project, set);
                var l = body.Links[k - 1];
                var g = body.OriginalLink(k - 1);
                Console.WriteLine($"{path}, тело {part.Index + 1} «{part.NodeName}», связь {k} ({l.KindText}): " +
                                  (l.IsRope ? $"длина {l.MaxDistance.ToString("0.###", inv)} см (в игре {g.MaxDistance.ToString("0.###", inv)}), " : "") +
                                  $"сила {l.Strength.ToString("0.###", inv)} (в игре {g.Strength.ToString("0.###", inv)}), " +
                                  $"мягкость {l.Softness.ToString("0.###", inv)} (в игре {g.Softness.ToString("0.###", inv)}); изменено моделей в проекте: {set.Models.Count}.");
                return 0;
            }
            default:
                return Fail("eck physics [show|mass|material|link] — справка: eck help");
        }
    }

    /// <summary>eck anim import | read | own | remove (0.9.63): movements of the project's own.</summary>
    private static int OwnAnim(Options o)
    {
        var what = o.Positional[1];
        EckProject Project() => EckProject.Load(o.Get("project") ?? throw new ArgumentException("Не указан проект: --project <папка>"));
        if (what is "own" or "remove")
        {
            var project = Project();
            var problems = new List<string>();
            var all = MotionEdits.Load(project, problems);
            if (what == "remove")
            {
                var name = o.Arg(2, "название");
                var gone = all.FirstOrDefault(l => l.Motion.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Движения «{name}» в проекте нет");
                MotionEdits.Remove(project, gone.Motion);
                all.Remove(gone);
                Console.WriteLine($"Убрано: «{gone.Motion.Name}» (файлы — в backups)");
            }
            if (all.Count == 0)
                Console.WriteLine("Своих движений в проекте нет. Добавить: eck anim import <файл> --project <папка>");
            foreach (var l in all)
                Console.WriteLine($"«{l.Motion.Name}» ({l.Motion.Id:x8}): {MotionFacts.Say(l.Motion, l.Clip)}{(MotionEdits.Problem(l) is { } bad ? " — ОШИБКА: " + bad : "")}");
            foreach (var p in problems)
                Console.WriteLine("  " + p);
            return problems.Count > 0 ? 1 : 0;
        }
        using var game = OpenGame(o);
        var body = MotionImport.Body(game);
        var file = o.Arg(2, "файл");
        var source = MotionImport.Read(file, o.Get("action"));
        var made = MotionEdits.Make(source, Path.GetFullPath(file), body, o.Get("name"));
        Console.WriteLine($"{Path.GetFileName(file)}: {source}");
        if (source.Actions.Count > 1)
            Console.WriteLine($"  в файле движений {source.Actions.Count}, другое — ключом --action: {string.Join(", ", source.Actions.Take(30).Select(a => $"«{a.Name}» ({a.Frames})"))}{(source.Actions.Count > 30 ? "…" : "")}");
        Console.WriteLine($"  «{made.Motion.Name}»: {MotionFacts.Say(made.Motion, made.Clip)}");
        var cut = MotionCut.Of(made.Clip, made.Motion, body);
        if (cut.Strike > 0)
            Console.WriteLine($"  удар проходит перед ним на кадре {made.Motion.First + (int)cut.Moment}: в {cut.Reach / 100:0.00} м, на высоте {cut.High / 100:0.00} м");
        // (for the kit's own movements, src/Eck.Core/Motions/Ready)
        if (o.Get("icon") is { } icon)
            File.WriteAllBytes(icon, MotionPicture.IconPng(cut, body));
        if (o.Get("clip") is { } clip)
            File.WriteAllBytes(clip, made.Clip.Write());
        if (what == "import")
        {
            var project = Project();
            MotionEdits.Save(project, made);
            Console.WriteLine($"  в проекте: {MotionEdits.PathOf(project, made.Motion)}. Дальше — способность с блоком «Своё движение»: eck abilities add <проект> kick|kipup или «Свои способности» в редакторе");
        }
        return 0;
    }

    /// <summary>eck anim list | export (0.9.50).</summary>
    private static int Anim(Options o)
    {
        if (o.Positional.ElementAtOrDefault(1) is "import" or "read" or "own" or "remove")
            return OwnAnim(o);
        using var game = OpenGame(o);
        var races = Eck.Core.Characters.RaceTable.Load(game).Values.OrderBy(r => r.Id).ToList();
        var who = o.Get("race") ?? "1";
        var race = races.FirstOrDefault(r => int.TryParse(who, out int id) ? r.Id == id : r.Name.Equals(who, StringComparison.OrdinalIgnoreCase) || r.Body.Equals(who, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"Нет расы «{who}»: есть {string.Join(", ", races.Select(r => $"{r.Id} {r.Name}"))}");
        var motions = Eck.Core.Characters.HumanoidMotions.Load(game) ?? throw new InvalidDataException("Движения игры (Resource.rpk/humanoid.rsq) не читаются");
        var holds = AnimationExport.Holds;
        var hold = holds.FirstOrDefault(h => h.Key == (o.Get("hold") ?? "empty"));
        if (hold.Key == null)
            throw new ArgumentException($"Нет хвата «{o.Get("hold")}»: есть {string.Join(", ", holds.Select(h => $"{h.Key} ({h.Title})"))}");
        var list = AnimationExport.MotionsOf(motions, race.MotionSet, hold.Style);
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "list":
                Console.WriteLine($"{race.Id} {race.Name}, {hold.Title}: движений {list.Count}");
                foreach (var m in list)
                    Console.WriteLine($"  {m.Name,-16} ключей {m.Motion.Keys.Count,2}, {((m.Motion.Keys[^1].Time - m.Motion.Keys[0].Time + (m.Motion.Loops ? m.Motion.Keys[0].Time : 0)) / 100).ToString("0.00", CultureInfo.InvariantCulture)} с{(m.Motion.Loops ? ", по кругу" : "")}");
                return 0;
            case "export":
            {
                var file = Path.GetFullPath(o.Arg(2, "файл.glb"));
                if (o.Has("all"))
                    list = AnimationExport.All(motions);
                if (o.Get("motion") is { } one)
                    list = list.Where(m => m.Name.Equals(one, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } found ? found
                        : throw new ArgumentException($"Нет движения «{one}»: см. eck anim list");
                var made = AnimationExport.Save(game, race.Id, file, list);
                Console.WriteLine($"{made.File}: {made.Race}, костей {made.Bones}, вершин {made.Vertices}, движений {made.Motions.Count}");
                return 0;
            }
            default:
                return Fail("eck anim [list|export|import|read|own|remove] — справка: eck help");
        }
    }

    /// <summary>The kit's start level, the island, into a project (0.9.75).</summary>
    private static int IslandCommand(Options o)
    {
        using var game = OpenGame(o);
        var folder = o.Arg(1, "папка проекта");
        var project = Directory.Exists(folder) && File.Exists(Path.Combine(folder, EckProject.FileName)) ? EckProject.Load(folder) : EckProject.Create(folder, Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))), game.Install);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var ready = Eck.Core.Levels.Island.IslandStore.Ready(game, LevelObjects.Globals.Load(game), t => Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.0} {t}"));
        Eck.Core.Levels.Island.IslandStore.Lay(game, LevelObjects.Globals.Load(game), project, anew: o.Has("anew"));
        Console.WriteLine($"Остров в проекте {project.Directory} ({clock.Elapsed.TotalSeconds:0.0} с)");
        foreach (var line in File.ReadAllLines(Path.Combine(ready.Directory, "ready")))
            Console.WriteLine("  " + line);
        return 0;
    }

    /// <summary>The events of the project's levels (0.9.53): the list, a new one from a template, a check with what the game gets.</summary>
    private static int RulesCommand(Options o)
    {
        var what = o.Positional.ElementAtOrDefault(1);
        if (what is null)
        {
            foreach (var t in RuleTemplates.All)
                Console.WriteLine($"  {t.Key,-8} {t.Title}: {t.Help}");
            return 0;
        }
        var project = EckProject.Load(o.Arg(what is "add" or "check" ? 2 : 1, "проект"));
        var problems = new List<string>();
        if (what == "add")
        {
            var level = o.Arg(3, "уровень");
            level = level == "startroom" ? StartRoomLevel.ProjectSource.ToString() : level.Contains('/') ? level : $"Resource.rpk/{level}{(level.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? "" : ".rfc")}";
            var key = o.Arg(4, "заготовка");
            var made = (RuleTemplates.All.FirstOrDefault(t => t.Key == key) ?? throw new ArgumentException($"Нет заготовки «{key}»: {string.Join(", ", RuleTemplates.All.Select(t => t.Key))}")).Make();
            var set = RuleEdits.Load(project, level, problems);
            if (problems.Count > 0)
                throw new InvalidDataException(problems[0]);
            set.Rules.Add(made);
            RuleEdits.Save(project, set, $"новое «{made.Name}»");
            Console.WriteLine($"В проекте: «{made.Name}» — {RuleEdits.PathOf(project, level)}");
        }
        foreach (var set in RuleEdits.LoadAll(project, problems))
        {
            Console.WriteLine($"{RuleEdits.LevelName(set.Level)}:");
            foreach (var r in set.Rules)
            {
                Console.WriteLine($"  «{r.Name}»{(r.Off ? " (выключено)" : "")}: {RuleEvents.SayWhole(r)}{(r.IsBeing ? "" : $", блоков {r.Nodes.Count}")}");
                foreach (var n in r.Nodes.Where(_ => what == "check"))
                    Console.WriteLine($"      {n.Id}. {AbilityBlocks.Find(n.Kind)?.Title}: {AbilityBlocks.Say(n)} → {n.Next}{(AbilityBlocks.Find(n.Kind)?.Ways is { } w ? $" ({w.Yes}), {n.Other} ({w.No})" : "")}");
                foreach (var p in RuleEdits.Problems(r, set))
                    Console.WriteLine($"      {(p.Fatal ? "ОШИБКА" : "замечание")}: {p.Text}");
            }
            if (what == "check" && AssetPath.TryParse(set.Level, out var path))
                Console.WriteLine(RuleEdits.Lines(RuleEdits.Ready(set), TriggerTemplates.LocaleOfLevel(path.Entry)?.Id ?? 2));
        }
        foreach (var p in problems)
            Console.WriteLine("  " + p);
        return problems.Count > 0 ? 1 : 0;
    }

    /// <summary>The ground of a level of a project, by strokes given in words (0.9.70): centimetres everywhere.</summary>
    private static int GroundCommand(Options o)
    {
        var project = EckProject.Load(o.Arg(1, "проект"));
        var name = o.Arg(2, "уровень");
        var level = name == "startroom" ? StartRoomLevel.ProjectSource : AssetPath.Parse(name.Contains('/') ? name : $"Resource.rpk/{name}{(name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? "" : ".rfc")}");
        using var game = OpenGame(o);
        byte[] data = project.FindLevel(level) is { } saved ? File.ReadAllBytes(project.LevelPath(saved))
            : StartRoomLevel.IsProjectSource(level) ? StartRoomLevel.Build(game, LevelObjects.Globals.Load(game), new StartRoomOptions(Opponent: !o.Has("no-opponent"))).Write() : game.Read(level);
        var doc = new LevelDocument(level, data);
        var ground = LevelGrounds.Load(game, level, LevelGrounds.Find(project, level), out var file, out var problem);
        if (problem != null)
            return Fail("Земля: " + problem);
        var words = o.Positional.Skip(3).ToList();
        if (ground == null && words.Count > 0)
        {
            string palette = words[0] == "palette" && words.Count > 1 ? words[1] : "UWB6G";
            if (LevelTerrain.LoadPalette(game, StoryStart.Level, palette) == null)
                return Fail($"Нет набора земли «{palette}» в игре");
            ground = Ground.New(doc.Grid!, palette) ?? throw new InvalidDataException("Сетка этого уровня земли не вмещает");
        }
        if (ground == null)
        {
            Console.WriteLine("Земли у уровня нет.");
            return 0;
        }
        doc.TakeGround(ground, file);
        float F(string t) => float.Parse(t.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
        int strokes = 0;
        for (int i = 0; i < words.Count;)
        {
            var act = words[i++];
            string Next() => i < words.Count ? words[i++] : throw new ArgumentException($"«{act}»: не хватает чисел");
            if (act == "palette")
            {
                Next();
                continue;
            }
            var brush = new GridBrush(doc.Grid!);
            if (act == "cells")
            {
                // every built cell, or those a circle touches
                bool all = i < words.Count && words[i] == "all";
                (float x, float z, float r) = all ? (0, 0, 0) : (F(Next()), F(Next()), F(Next()));
                if (all)
                    i++;
                var was = GridState.Of(doc.Grid!);
                var cells = Enumerable.Range(0, doc.Grid!.CellCount).Select(k => (Column: k % doc.Grid.Width, Row: k / doc.Grid.Width))
                    .Where(c => brush.IsBuilt(c.Column, c.Row) && (all || System.Numerics.Vector2.Distance(doc.Grid.CellCentre(c.Column, c.Row), new(x, z)) < r + 300)).Where(c => brush.MakeGround(c.Column, c.Row)).ToHashSet();
                bool Was(int c, int r2) => c >= 0 && r2 >= 0 && c < doc.Grid.Width && r2 < doc.Grid.Height && (was.Walls[r2 * doc.Grid.Width + c] & LevelTerrain.TerrainCell) != 0;
                doc.SetGrid(brush.State, "земля");
                var lay = new GroundStroke(ground, doc.Grid);
                foreach (var (c, r2) in cells)
                    lay.Lay(c, r2, Was);
                if (lay.End() is { } laid)
                    doc.SetGround(laid, "земля");
                Console.WriteLine($"Клеток стало землёй: {cells.Count}");
                continue;
            }
            var stroke = new GroundStroke(ground, doc.Grid!);
            var at = new System.Numerics.Vector2(F(Next()), F(Next()));
            float radius = F(Next());
            switch (act)
            {
                case "raise": stroke.Touch(GroundAct.Raise, at, radius, F(Next())); break;
                case "lower": stroke.Touch(GroundAct.Lower, at, radius, F(Next())); break;
                case "rough": stroke.Touch(GroundAct.Rough, at, radius, F(Next())); break;
                case "level": stroke.Touch(GroundAct.Level, at, radius, 1, level: F(Next())); break;
                case "smooth": stroke.Touch(GroundAct.Smooth, at, radius, 1); break;
                case "hole": stroke.Touch(GroundAct.Hole, at, radius, 1); break;
                case "fill": stroke.Touch(GroundAct.Fill, at, radius, 1); break;
                case "paint": stroke.Touch(GroundAct.Paint, at, radius, 1, Next()); break;
                case "clean": stroke.Touch(GroundAct.Paint, at, radius, 1); break;
                case "dry": stroke.Dry(at, radius); break;
                case "water" or "sea":
                {
                    // as the brush does: a hollow so deep, the water a palm under its edge, the bed of the set
                    float depth = F(Next()), edge = ground.HeightAt(at.X, at.Y);
                    var (tx, tz) = ground.VertexAt(at.X, at.Y);
                    float level2 = ground.Pools.TryGetValue((tx / Ground.T, tz / Ground.T), out var water) && edge < water ? water : edge - 12;
                    stroke.Pour(at, radius, depth, level2, LevelTerrain.LoadPalette(game, StoryStart.Level, ground.File.Palette) is { } bed ? GroundNames.BedOf(bed) : null, sea: act == "sea");
                    break;
                }
                default: return Fail($"Не понято «{act}»: palette, cells, raise, lower, level, rough, smooth, paint, clean, water, sea, dry, hole, fill");
            }
            if (stroke.End() is { } change)
            {
                doc.SetGround(change, act);
                strokes++;
            }
        }
        if (words.Count > 0)
        {
            var entry = project.SaveLevel(level, doc.Write(), strokes);
            LevelGrounds.Keep(project, entry, doc.GroundChanges());
        }
        int shown = Enumerable.Range(0, doc.Grid!.CellCount).Count(k => (doc.Grid.Walls[k] & LevelTerrain.TerrainCell) != 0);
        Console.WriteLine($"Земля: набор {ground.File.Palette}, {ground.Width} × {ground.Height} блоков, клеток с землёй {shown}{(ground.IsNew ? ", вся своя" : "")}; своего в проекте {(LevelGrounds.Find(project, level)?.Length ?? 0) / 1024.0:0.#} КБ");
        if (LevelTerrain.LoadPalette(game, StoryStart.Level, ground.File.Palette) is { } set)
            Console.WriteLine($"Краски набора «{GroundNames.OfSet(ground.File.Palette)}»: " + string.Join(", ", set.Paints.Select(p => $"\"{p}\" — {GroundNames.OfPaint(p).ToLowerInvariant()}")));
        return 0;
    }

    private static readonly string[] SkyKeys = ["day", "morning", "dusk", "night", "grey", "rain", "storm", "fog"];

    /// <summary>Who trades in the levels of a project: a list, one more, one less, what he might have (0.9.72).</summary>
    private static int TradeCommand(Options o)
    {
        var project = EckProject.Load(o.Arg(1, "папка проекта"));
        var level = o.Get("level") is { } name ? AssetPath.TryParse(name, out var p) ? p : new AssetPath("Resource.rpk", name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? name : name + ".rfc") : StartRoomLevel.ProjectSource;
        if (o.Get("money") is { } money)
            TradeEdits.KeepStart(project, int.Parse(money, System.Globalization.CultureInfo.InvariantCulture));
        if (o.Get("who") is { } who)
        {
            uint number = Convert.ToUInt32(who, 16);
            if (o.Has("remove"))
                TradeEdits.Keep(project, level, number, null);
            else
            {
                var t = TradeEdits.Find(project, level, number) ?? new Trader();
                t.Number = number;
                t.Name = o.Get("name") ?? t.Name;
                if (o.Get("goods") is { } goods)
                    t.Goods = Enum.Parse<Goods>(goods, true);
                if (o.Get("rank") is { } rank)
                    t.Rank = Enum.Parse<GoodsRank>(rank, true);
                if (o.Get("amount") is { } amount)
                    t.Amount = Enum.Parse<GoodsAmount>(amount, true);
                float Part(string key, float now) => o.Get(key) is { } v ? float.Parse(v, System.Globalization.CultureInfo.InvariantCulture) / 100 : now;
                t.Asks = Part("asks", t.Asks);
                t.Gives = Part("gives", t.Gives);
                t.Purse = o.Get("purse") is { } purse ? int.Parse(purse) : t.Purse;
                t.Minutes = o.Get("every") is { } every ? int.Parse(every) : t.Minutes;
                if (o.Get("always") is { } always)
                    t.Always = always.Split(',').Select(a => a.Split('x')).Select(a => new TraderThing { Item = uint.Parse(a[0]), Count = a.Length > 1 ? int.Parse(a[1]) : 1 }).ToList();
                TradeEdits.Keep(project, level, number, t);
            }
        }
        var file = TradeEdits.Load(project);
        Console.WriteLine($"У героя в начале новой игры: {TradeEdits.Money(file.Start)}");
        if (file.Levels.Count == 0)
            Console.WriteLine("Никто не торгует.");
        foreach (var set in file.Levels)
            foreach (var t in set.Traders)
                Console.WriteLine($"{RuleEdits.LevelName(set.Level)}: {t.Creature} «{t.Name}» — {t.Describe()}; берёт {t.Asks * 100:0} % цены, даёт {t.Gives * 100:0} %, денег {(t.Purse == 0 ? "сколько нужно" : TradeEdits.Money(t.Purse))}");
        if (o.Has("sample"))
        {
            using var game = OpenGame(o);
            var globals = LevelObjects.Globals.Load(game);
            var things = Hero.ThingsOf(game, ItemEdits.Build(game, project));
            var food = TradeEdits.Food(project);
            foreach (var t in file.Levels.SelectMany(l => l.Traders))
                Console.WriteLine($"{(t.Name.Length > 0 ? t.Name : t.Creature)}, для примера ({TradeEdits.Common(things, t).Count} видов вещей): " +
                                  string.Join(", ", TradeEdits.Sample(things, t, food, (int)t.Number).Select(id => TradeEdits.NameOf(id) ?? ItemWords.Of(ItemCatalog.Title(globals, id), globals.Database.Name(id)) ?? ItemCatalog.Title(globals, id))));
        }
        return 0;
    }

    /// <summary>The sky and the weather over the levels of a project (0.9.69).</summary>
    private static int SkyCommand(Options o)
    {
        if (o.Positional.Count < 2)
        {
            foreach (var (key, p) in SkyKeys.Zip(LevelSky.Presets))
                Console.WriteLine($"  {key,-8} {p.Name}: {p.Tip} ({p.Sky.Describe()})");
            return 0;
        }
        var project = EckProject.Load(o.Arg(1, "проект"));
        if (o.Positional.Count > 2)
        {
            var level = o.Arg(2, "уровень");
            var path = level == "startroom" ? StartRoomLevel.ProjectSource : AssetPath.Parse(level.Contains('/') ? level : $"Resource.rpk/{level}{(level.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? "" : ".rfc")}");
            var which = o.Arg(3, "готовое");
            int at = Array.IndexOf(SkyKeys, which);
            if (at < 0 && which != "none")
                return Fail($"Нет готового «{which}»: {string.Join(", ", SkyKeys)}, none");
            LevelSky? sky = at < 0 ? null : LevelSky.Presets[at].Sky;
            if (sky != null)
            {
                float Of(string name, float was, float scale = 1) => o.Get(name) is { } t ? float.Parse(t.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * scale : was;
                sky = (sky with
                {
                    Hour = Of("hour", sky.Hour), Turn = Of("turn", sky.Turn), Clouds = Of("clouds", sky.Clouds, 0.01f), Rain = Of("rain", sky.Rain, 0.01f), Fog = Of("fog", sky.Fog), Wind = Of("wind", sky.Wind, 0.01f),
                    DayMinutes = Of("day", sky.DayMinutes), OpenAir = !o.Has("indoors"),
                }).Bounded();
            }
            LevelSkies.Keep(project, path, sky);
        }
        var all = LevelSkies.All(project);
        foreach (var (level, sky) in all)
            Console.WriteLine($"{(StartRoomLevel.IsProjectSource(level) ? "стартовая комната" : Path.GetFileNameWithoutExtension(level.Entry))}: {sky.Describe()}{(sky.OpenAir ? "" : ", звуки подземелья")}" +
                              (LevelSkies.IsOfTheStory(level) ? "" : " (в сюжете этой карты нет: небо видно, если игра начинается в ней)"));
        if (all.Count == 0)
            Console.WriteLine("Ни у одного уровня проекта нет неба.");
        return 0;
    }

    /// <summary>The project's own abilities (0.9.52): the list, a new one from a template, a check.</summary>
    private static int AbilitiesCommand(Options o)
    {
        var what = o.Positional.ElementAtOrDefault(1);
        if (what is null)
        {
            foreach (var t in AbilityTemplates.All)
                Console.WriteLine($"  {t.Key,-8} {t.Title}: {t.Help}");
            return 0;
        }
        var project = EckProject.Load(o.Arg(what is "add" or "check" ? 2 : 1, "проект"));
        var problems = new List<string>();
        var all = AbilityEdits.Load(project, problems);
        if (what == "add")
        {
            var key = o.Arg(3, "заготовка");
            var a = (AbilityTemplates.All.FirstOrDefault(t => t.Key == key) ?? throw new ArgumentException($"Нет заготовки «{key}»: {string.Join(", ", AbilityTemplates.All.Select(t => t.Key))}")).Make();
            a.Number = AbilityEdits.NextNumber(all, a.Domain);
            // the next free place of the bar: the game puts the first two powers itself
            if (a.OnBar || a.Kind == AbilityKind.Passive)
                a.Slot = a.Kind == AbilityKind.Passive ? 1 : Enumerable.Range(3, 8).FirstOrDefault(s => all.All(x => !x.OnBar || x.Slot != s));
            if (AbilityTemplates.All.First(t => t.Key == key).Motion is { } motion)
            {
                using var game = OpenGame(o);
                MotionEdits.Prepare(project, a, motion, MotionImport.Body(game));
            }
            AbilityEdits.Save(project, a);
            all.Add(a);
            Console.WriteLine($"В проекте: «{a.Name}» — {PowerKey.DomainName(a.Domain)}, номер {a.Identity:X}, {(a.OnBar ? $"ячейка панели {a.Slot}" : a.By is AbilityStart.Fallen ? "когда сбили с ног" : a.By is AbilityStart.Bar ? "работает сама" : "Alt + левая кнопка мыши")}");
        }
        foreach (var a in all)
        {
            Console.WriteLine($"«{a.Name}» ({a.Identity:X}, {PowerKey.DomainName(a.Domain)}): {AbilityEdits.Describe(a)}");
            foreach (var n in a.Nodes.Where(_ => what == "check"))
                Console.WriteLine($"    {n.Id}. {AbilityBlocks.Find(n.Kind)?.Title}: {AbilityBlocks.Say(n)} → {n.Next}{(AbilityBlocks.Find(n.Kind)?.Ways is { } w ? $" ({w.Yes}), {n.Other} ({w.No})" : "")}");
            foreach (var p in AbilityEdits.Problems(a))
                Console.WriteLine($"    {(p.Fatal ? "ОШИБКА" : "замечание")}: {p.Text}");
        }
        foreach (var p in problems)
            Console.WriteLine("  " + p);
        if (what == "check")
            Console.WriteLine(System.Text.Encoding.Latin1.GetString(AbilityEdits.Compile(AbilityEdits.Ready(all))));
        return problems.Count > 0 ? 1 : 0;
    }


    /// <summary>eck talk list | show | new | give | tie | remove (0.9.50).</summary>
    private static int Talk(Options o)
    {
        using var game = OpenGame(o);
        var globals = LevelObjects.Globals.Load(game);
        var things = LevelObjects.ContainerItems(globals, int.MaxValue);
        string Thing(uint id) => things.FirstOrDefault(t => t.Ref == id)?.Label ?? $"G{id}";
        OwnTalk Own(EckProject project, string text) => TalkEdits.Load(project).FirstOrDefault(t => t.Id.ToString() == text || t.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
                                                        ?? throw new ArgumentException($"В проекте нет разговора «{text}»: см. eck talk list --project");
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "list":
            {
                if (o.Get("project") is { } dir)
                {
                    var project = EckProject.Load(dir);
                    var faults = new List<string>();
                    foreach (var t in TalkEdits.Load(project, faults))
                    {
                        Console.WriteLine($"{t.Id}  «{t.Name}»: {TalkEdits.Describe(t)}; у кого: {(TalkEdits.UsedIn(project, t.Id) is { Count: > 0 } used ? string.Join(", ", used.Select(u => $"{u.Level} — {u.Creatures}")) : "ни у кого")}");
                        foreach (var p in TalkEdits.Problems(t, CharacterRoles.Load(game)))
                            Console.WriteLine($"    {(p.Fatal ? "ошибка" : "внимание")}: {p.Text}");
                    }
                    foreach (var f in faults)
                        Console.WriteLine("ошибка: " + f);
                    return faults.Count > 0 ? 1 : 0;
                }
                var names = CharacterRoles.Load(game);
                foreach (var (id, role, entry) in TalkEdits.GameTalks(game))
                    Console.WriteLine($"{id,6}  {role.Name,-16} с {(entry.Target == 0 ? "кем угодно" : names.Name(entry.Target)),-14} тем {entry.Talk!.Topics.Count,2}, реплик {entry.Talk.Topics.Sum(t => t.AllLines().Count())}");
                Console.WriteLine("Готовые разговоры для eck talk new: " + string.Join(", ", TalkTemplates.All.Select(t => $"{t.Key} — {t.Title}")));
                return 0;
            }
            case "show":
            {
                var what = o.Arg(2, "номер");
                var talk = o.Get("project") is { } dir ? Own(EckProject.Load(dir), what)
                    : TalkEdits.GameTalks(game).Where(t => t.Id.ToString() == what || t.Role.Name.Equals(what, StringComparison.OrdinalIgnoreCase)).Select(t => OwnTalk.From(t.Id, t.Role.Name, t.Role, t.Entry)).FirstOrDefault()
                      ?? throw new ArgumentException($"У игры нет разговора «{what}»: см. eck talk list");
                Console.WriteLine($"{talk.Id} «{talk.Name}»: {TalkEdits.Describe(talk)}");
                foreach (var line in TalkPrint.Lines(talk, Thing))
                    Console.WriteLine(line);
                return 0;
            }
            case "new":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var key = o.Arg(3, "готовый разговор");
                var template = TalkTemplates.All.FirstOrDefault(t => t.Key == key) ?? throw new ArgumentException($"Готового разговора «{key}» нет: {string.Join(", ", TalkTemplates.All.Select(t => t.Key))}");
                var talk = template.Make();
                talk.Id = TalkEdits.NextId(project);
                talk.Name = o.Positional.ElementAtOrDefault(4) ?? template.Title;
                TalkEdits.Save(project, talk);
                Console.WriteLine($"{TalkEdits.PathOf(project, talk.Id)}: «{talk.Name}», {TalkEdits.Describe(talk)}");
                return 0;
            }
            case "give" or "tie":
            {
                // a talk for a creature; what it is to the player (0.9.55)
                var project = EckProject.Load(o.Arg(2, "проект"));
                PlayerTies.Kind? tie = o.Positional[1] != "tie" ? null : PlayerTies.All.FirstOrDefault(k => k.Title.Equals(o.Arg(3, "кто"), StringComparison.OrdinalIgnoreCase) || k.Tie.ToString().Equals(o.Arg(3, "кто"), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"Кто он игроку: {string.Join(", ", PlayerTies.All.Select(k => k.Title.ToLowerInvariant()))}");
                uint id = tie != null || o.Arg(3, "разговор") is "none" or "нет" ? 0 : Own(project, o.Arg(3, "разговор")).Id;
                if (!int.TryParse(o.Arg(4, "номер существа"), out int index))
                    throw new ArgumentException("Нужен номер существа в уровне (его показывает eck ai level)");
                var name = o.Get("level");
                var source = name == null ? StartRoomLevel.ProjectSource : new AssetPath("Resource.rpk", name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? name : name + ".rfc");
                var doc = new LevelDocument(source, project.FindLevel(source) is { } mine && File.Exists(project.LevelPath(mine)) ? File.ReadAllBytes(project.LevelPath(mine))
                    : StartRoomLevel.IsProjectSource(source) ? StartRoomLevel.EditableFile(game, globals) : game.Read(source));
                var creature = doc.Creatures.ElementAtOrDefault(index) ?? throw new ArgumentException($"Существа {index} нет: в уровне их {doc.Creatures.Count}, считая с 0");
                var record = doc.CharacterOf(creature) is { } r && CharacterRecord.Roles(r) != null ? r : throw new InvalidDataException("У этого существа роли не правятся");
                var roles = TalkEdits.Roles(game, project);
                doc.SetCharacter(creature, tie != null ? PlayerTies.Give(roles, record, tie.Tie) : CharacterRecord.WithRoles(record, TalkEdits.With(roles, CharacterRecord.Roles(record)!, id)), "разговор");
                project.SaveLevel(source, doc.Write(), 1);
                Console.WriteLine($"{source}, существо {index} «{CharacterRecord.Name(record)}»: роли {roles.Describe(CharacterRecord.Roles(doc.CharacterOf(creature)!)!)}");
                return 0;
            }
            case "remove":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var talk = Own(project, o.Arg(3, "разговор"));
                if (TalkEdits.UsedIn(project, talk.Id) is { Count: > 0 } used)
                    return Fail($"Разговор есть у существ: {string.Join(", ", used.Select(u => $"{u.Level} — {u.Creatures}"))}. Сначала уберите у них: eck talk give <проект> none <номер>");
                TalkEdits.Remove(project, talk.Id);
                Console.WriteLine($"«{talk.Name}» убран (файл — в backups)");
                return 0;
            }
            default:
                return Fail("eck talk [list|show|new|give|tie|remove] — справка: eck help");
        }
    }

    /// <summary>eck races list | set | reset (0.9.44).</summary>
    private static int Races(Options o)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        using var game = OpenGame(o);
        var races = RaceStats.Read(game.Read(RaceStats.Target));
        RaceNumbers Race(string text) => races.FirstOrDefault(r => int.TryParse(text, out int id) ? r.Id == id : r.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
                                         ?? throw new ArgumentException($"Нет расы «{text}»: есть {string.Join(", ", races.Select(r => $"{r.Id} {r.Name}"))}");
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "list":
            {
                var set = o.Get("project") is { } dir ? RaceStats.Load(EckProject.Load(dir)) : new RaceEditSet();
                Console.WriteLine($"{"раса",-32}" + string.Concat(RaceStats.Fields.Select(f => $"{f.Key,10}")) + "   (* — изменено в проекте, ! — в игре задаёт код, не база)");
                foreach (var r in races)
                    Console.WriteLine($"{$"{r.Id} {r.Title}",-32}" + string.Concat(RaceStats.Fields.Select(f =>
                        $"{(set.Get(r.Id, f.Key) is { } v ? v.ToString("0.##", inv) + "*" : r[f.Key].ToString("0.##", inv)) + (RaceStats.SetByCode(r.Id, f.Key) ? "!" : ""),10}")));
                foreach (var f in RaceStats.Fields)
                    Console.WriteLine($"  {f.Key,-10} {f.Title}{(f.Unit is "" or "×" ? "" : ", " + f.Unit)}: {f.Help}");
                return 0;
            }
            case "set":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var race = Race(o.Arg(3, "раса"));
                var field = RaceStats.Find(o.Arg(4, "поле")) ?? throw new ArgumentException($"Нет поля «{o.Arg(4, "поле")}»: есть {string.Join(", ", RaceStats.Fields.Select(f => f.Key))}");
                var text = o.Arg(5, "число | game");
                var set = RaceStats.Load(project);
                set.Set(race, field.Key, text == "game" ? null : float.Parse(text.Replace(',', '.'), inv));
                RaceStats.Save(project, set);
                Console.WriteLine($"{race.Title}: {field.Title} {field.Show(set.Get(race.Id, field.Key) ?? race[field.Key])} (в игре {field.Show(race[field.Key])}) — в тестовой копии и в моде");
                return 0;
            }
            case "reset":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var set = RaceStats.Load(project);
                if (o.Positional.ElementAtOrDefault(3) is { } who)
                    set.Reset(Race(who).Id);
                else
                    set = new RaceEditSet();
                RaceStats.Save(project, set);
                Console.WriteLine($"Характеристики рас проекта: {RaceStats.Describe(set)}");
                return 0;
            }
            default:
                return Fail("eck races [list|set|reset] — справка: eck help");
        }
    }

    private static int Ai(Options o)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "level":
            {
                using var game = OpenGame(o);
                var arg = o.Arg(2, "Пакет.rpk/уровень.rfc или файл.rfc");
                var engine = o.Get("project") is { } dir ? AiEngineSettings.Load(EckProject.Load(dir)) : new AiEngineSettings();
                LevelDocument doc = File.Exists(arg)
                    ? new LevelDocument(new AssetPath("Resource.rpk", Path.GetFileName(arg)), File.ReadAllBytes(arg))
                    : new LevelDocument(AssetPath.Parse(arg), game.Read(AssetPath.Parse(arg)));
                var roles = CharacterRoles.Load(game);
                Console.WriteLine($"{arg}: числа движка — {AiEngineSettings.Describe(engine)}");
                int n = 0;
                foreach (var c in doc.Creatures.Where(c => c.FromLevelBase))
                {
                    if (doc.CharacterOf(c) is not { } r || CreatureAi.Traits(r) is not { } t)
                        continue;
                    n++;
                    var list = CharacterRecord.Roles(r);
                    var powers = CreatureAi.Powers(r)?.Keys.Select(CreatureAi.PowerTitle).ToList() ?? [];
                    Console.WriteLine($"  {n}. {CharacterRecord.Name(r)} (шаблон {c.Template}): агрессия {t.Aggression}, смелость {t.Courage}, " +
                                      $"умение {t.Skill.ToString("0.#", inv)}" + (t.Decay > 0 ? $", разложение {t.Decay.ToString("0.##", inv)}" : "") +
                                      (powers.Count > 0 ? $", силы в бою: {string.Join(", ", powers)}" : "") +
                                      (list != null ? $"; роли: {roles.Describe(list)}" : "; роли старой записи"));
                    Console.WriteLine("     " + AiRules.Outlook(roles, list, t, engine));
                }
                if (n == 0)
                    Console.WriteLine("  существ с записью в базе уровня нет");
                return 0;
            }
            case "engine":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                var s = (o.Has("game") && o.Get("game") == null) || o.Has("reset") ? new AiEngineSettings() : AiEngineSettings.Load(project);
                float? Num(string name) => o.Get(name) is { } v ? float.Parse(v.Replace(',', '.'), inv) : null;
                if (Num("detect") is { } d) s.DetectionMetres = d;
                if (Num("keep") is { } k) s.KeepMetres = k;
                if (Num("hostility") is { } h) s.HostilityFactor = h;
                if (Num("restraint") is { } q) s.RestraintSquare = q;
                if (Num("memory") is { } m) s.MemoryFactor = m;
                if (Num("chase-still") is { } still) s.ChaseStillMetres = still;
                if (Num("chase-moving") is { } moving) s.ChaseMovingMetres = moving;
                AiEngineSettings.Save(project, s);
                Console.WriteLine($"Числа ИИ проекта «{project.Name}»: {AiEngineSettings.Describe(s)}" +
                                  (s.IsEmpty ? "" : " — в тестовой копии и в моде, сборка V 0.9.5.2g"));
                return 0;
            }
            case "rules":
            {
                var engine = o.Get("project") is { } dir ? AiEngineSettings.Load(EckProject.Load(dir)) : new AiEngineSettings();
                Console.WriteLine($"Правила движка по коду V 0.9.5.2g (в игре не измерено); числа — {AiEngineSettings.Describe(engine)}:");
                foreach (var (title, text) in AiRules.Rules(engine))
                    Console.WriteLine($"  {title}: {text}");
                return 0;
            }
            default:
                return Fail("eck ai [level|engine|rules] — справка: eck help");
        }
    }

    private static int Net(Options o)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        double Num(string name, double fallback) => o.Get(name) is { } v ? double.Parse(v.Replace(',', '.'), inv) : fallback;
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "demo":
            {
                var opts = new NetRunOptions(
                    Clients: (int)Math.Clamp(Num("clients", 2), 1, 4), Seconds: Math.Clamp(Num("seconds", 20), 1, 600),
                    LatencyMs: Math.Clamp(Num("latency", 100), 0, 2000), JitterMs: Math.Clamp(Num("jitter", 20), 0, 1000),
                    Loss: Math.Clamp(Num("loss", 5), 0, 90) / 100, Predict: !o.Has("no-predict"), Interpolate: !o.Has("no-interp"));
                Console.WriteLine($"Прототип сети (§16): сервер и {opts.Clients} игрока-бота, задержка {opts.LatencyMs:0} мс ± {opts.JitterMs:0}, " +
                                  $"потери {opts.Loss * 100:0.#} %, {opts.Seconds:0} с игры" +
                                  (opts.Predict ? "" : ", без предсказания") + (opts.Interpolate ? "" : ", без интерполяции") + "…");
                var r = NetSession.Run(opts);
                Console.WriteLine(r.Summary);
                return r.EventsSame && r.Converged ? 0 : 1;
            }
            case "host":
            {
                var address = System.Net.IPAddress.Parse(o.Get("address") ?? "127.0.0.1");
                int port = (int)Num("port", 47610);
                double seconds = Math.Clamp(Num("seconds", 60), 1, 24 * 3600);
                using var server = new NetServer(new UdpTransport(new System.Net.IPEndPoint(address, port)));
                Console.WriteLine($"Сервер прототипа слушает {server.Transport.Local} ({seconds:0} с, Ctrl+C — стоп). Это не игра: " +
                                  "комната прототипа с дверью, бочкой и двумя существами. Подключение: eck net join " + server.Transport.Local);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                double dt = 1.0 / server.TickRate, next = 0, print = 0;
                while (clock.Elapsed.TotalSeconds < seconds)
                {
                    double now = clock.Elapsed.TotalSeconds;
                    if (now < next)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    next += dt;
                    server.Step(now);
                    if (now >= print)
                    {
                        print = now + 2;
                        Console.WriteLine($"  {now:0} с: тик {server.Tick}, игроков {server.Players.Count}" +
                                          (server.Players.Count > 0 ? " (" + string.Join(", ", server.Players.Select(p => $"{p.Name} {p.Address}")) + ")" : "") +
                                          $", событий {server.Events.Count}, отправлено {server.Transport.BytesSent / 1024.0:0.#} КБ");
                    }
                }
                Console.WriteLine($"Сервер остановлен: тиков {server.Tick}, событий {server.Events.Count}, пропущено команд {server.SkippedInputs}.");
                return 0;
            }
            case "join":
            {
                var arg = o.Arg(2, "адрес:порт сервера");
                var to = System.Net.IPEndPoint.Parse(arg);
                if (to.Port == 0)
                    to.Port = 47610;
                double seconds = Math.Clamp(Num("seconds", 30), 1, 24 * 3600);
                var bind = new System.Net.IPEndPoint(System.Net.IPAddress.IsLoopback(to.Address) ? System.Net.IPAddress.Loopback : System.Net.IPAddress.Any, 0);
                using var client = new NetClient(new UdpTransport(bind), to, o.Get("name") ?? "Игрок");
                NetBot? bot = null;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                double dt = 1.0 / NetServer.DefaultTickRate, next = 0, print = 0;
                Console.WriteLine($"Подключение к {to} как «{client.Name}» ({seconds:0} с; персонажем ходит бот)…");
                while (clock.Elapsed.TotalSeconds < seconds)
                {
                    double now = clock.Elapsed.TotalSeconds;
                    if (now < next)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    next += dt;
                    if (client.Connected && bot == null)
                        bot = new NetBot(client.Slot);
                    client.Step(now, bot?.Next(client, now) ?? default);
                    if (now >= print)
                    {
                        print = now + 2;
                        var p = client.Predicted.Position;
                        Console.WriteLine(client.Connected
                            ? $"  {now:0} с: место {client.Slot + 1}, id 0x{client.PlayerId:X8}, позиция ({p.X.ToString("0.00", inv)}, {p.Y.ToString("0.00", inv)}), " +
                              $"дверь {(client.DoorOpen ? "открыта" : "закрыта")}, RTT {client.Rtt * 1000:0} мс, снимков {client.Snapshots}, " +
                              $"событий {client.ReceivedEvents.Count}, исправлений {client.Corrections}, видно объектов {client.KnownIds.Count()}"
                            : $"  {now:0} с: {(now < 3 ? "ждём ответа сервера" : "сервер не отвечает")}");
                    }
                }
                bool ok = client.Connected;
                client.Leave();
                Console.WriteLine(ok ? $"Отключился: снимков {client.Snapshots}, событий {client.ReceivedEvents.Count}, исправлений своего {client.Corrections}." : "Сервер так и не ответил.");
                return ok ? 0 : 1;
            }
            case "manifest":
            {
                using var game = OpenGame(o);
                var path = AssetPath.Parse(o.Arg(2, "Пакет.rpk/уровень.rfc"));
                var doc = new LevelDocument(path, game.Read(path));
                var m = NetManifest.Build(doc, LevelObjects.Globals.Load(game));
                Console.WriteLine($"{m.Level}: " + string.Join(", ", m.Counts().OrderBy(c => c.Key).Select(c => $"{NetManifest.KindText(c.Key)} {c.Value}")) +
                                  $"; событий связей {m.Events.Count}");
                foreach (var kind in m.Entries.Select(e => e.Kind).Distinct().OrderBy(k => k))
                {
                    var (state, sync, spawn) = NetManifest.Rules(kind);
                    Console.WriteLine($"  {NetManifest.KindText(kind)}: состояние — {state}; синхронизация — {sync}; появление — {spawn}");
                }
                if (o.Get("project") is { } dir)
                    Console.WriteLine("Сохранено: " + m.Save(EckProject.Load(dir), path));
                else if (o.Get("out") is { } file)
                {
                    EckJson.Save(Path.GetFullPath(file), m, null);
                    Console.WriteLine("Сохранено: " + Path.GetFullPath(file));
                }
                return 0;
            }
            default:
                return Fail("eck net [demo|host|join|manifest] — справка: eck help");
        }
    }

    /// <summary>eck body (0.9.64): how the body of the player's character lives in the project's game.</summary>
    private static int Body(Options o)
    {
        var project = EckProject.Load(o.Arg(1, "проект"));
        var rules = BodyRules.Load(project);
        bool set = false;
        if (o.Get("grows") is { } grows)
        {
            rules.Grows = grows is "on" or "да" || (grows is "off" or "нет" ? false : throw new ArgumentException("--grows on|off"));
            set = true;
        }
        if (o.Get("begins") is { } begins)
        {
            rules.Begins = begins switch { "frail" => BodyBeginning.Frail, "made" => BodyBeginning.AsMade, _ => throw new ArgumentException("--begins frail|made") };
            set = true;
        }
        if (o.Get("pace") is { } pace)
        {
            rules.Pace = pace switch { "slow" => BodyPace.Slow, "usual" => BodyPace.Usual, "quick" => BodyPace.Quick, _ => throw new ArgumentException("--pace slow|usual|quick") };
            set = true;
        }
        if (set)
            rules.Save(project);
        Console.WriteLine($"Развитие тела: {rules.Describe()}");
        Console.WriteLine($"{"",-9} {"здоровье",9} {"скорость",9} {"удары",7} {"сила",6} {"стойкость",10} {"тяжесть брони",14} {"несёт",7} {"в сумку",8} {"поднимет, кг",13}");
        foreach (var t in BodyTypes.All)
        {
            var p = t.Powers;
            Console.WriteLine($"{t.Title,-9} {"×" + p.Health.ToString("0.##"),9} {"×" + p.Speed.ToString("0.##"),9} {"×" + p.Tempo.ToString("0.##"),7} {"×" + p.Strength.ToString("0.##"),6} {p.Balance.ToString("+0.##;-0.##;0"),10} {"×" + p.Burden.ToString("0.##"),14} {p.Carries,7} {p.OneThing,8} {p.Lifts,13}");
        }
        return 0;
    }

    /// <summary>eck items [text] | show | set | new | own | remove | place | kinds (0.8.8, own items — 0.9.49).</summary>
    private static int Items(Options o)
    {
        var command = o.Positional.ElementAtOrDefault(1);
        if (command == "kinds")
        {
            foreach (var k in WeaponKinds.All)
                Console.WriteLine($"0x{k.Code:X3}  {k.Title,-36} {k.Hint}");
            return 0;
        }
        using var game = OpenGame(o);
        // the project is the first word of the commands that change it; its own items are in the lists from here on
        var changed = command is "set" or "new" or "own" or "remove" or "place" or "food" ? EckProject.Load(o.Arg(2, "проект")) : null;
        if (changed != null)
            ItemEdits.Show(game, changed);
        var globals = LevelObjects.Globals.Load(game);
        var db = globals.Database;
        string Title(uint id) => ItemCatalog.Title(globals, id);
        uint Number(int at) => uint.Parse(o.Arg(at, "номер").TrimStart('G', 'g'), CultureInfo.InvariantCulture);
        static OwnItem Mine(ItemEdits edits, uint id) => edits.OwnOf(id) ?? throw new ArgumentException($"Своего предмета {id} в проекте нет: eck items own <проект>");
        string About(OwnItem own) => $"{own.Id,6}  {Title(own.Id)} — из «{Title(own.From)}» ({own.From}), в базе игры «{own.Name}»" + (own.Model != null ? $"; модель {own.Model}" : "") +
                                     (own.Kind is { } k ? $"; тип — {WeaponKinds.Title(k)}" : "") + (own.Look != null ? "; свой вид" : "");
        switch (command)
        {
            case "new":
            {
                uint from = Number(3);
                var name = o.Arg(4, "название");
                var edits = ItemEdits.Load(changed!);
                var own = edits.AddOwn(changed!, globals, from, name);
                edits.Save(changed!);
                Console.WriteLine($"Свой предмет {own.Id} «{name}» сделан из «{Title(from)}» ({from}), в базе игры он «{own.Name}»." +
                                  (GameText.HasRussian(name) ? RussianLetters.Problem(game) is { } dark ? " " + dark : " Русские буквы в копии рисует комплект." : ""));
                Console.WriteLine("Числа, название и описание — eck items set, модель, тип и вид — eck items own, в уровень — eck items place.");
                return 0;
            }
            case "food":
            {
                var edits = ItemEdits.Load(changed!);
                var what = o.Positional.ElementAtOrDefault(3);
                if (what == null)
                {
                    foreach (var f in edits.Items.Where(i => i.Food != null))
                        Console.WriteLine($"{f.Id,6}  {Title(f.Id)} — {(f.Food!.Drink ? "питьё" : "еда")}, жира +{f.Food.Fat:0.#} %");
                    Console.WriteLine(edits.FoodCount == 0 ? "Еды и питья в проекте нет." : $"Еды и питья: {edits.FoodCount}");
                    foreach (var t in FoodTemplate.All)
                        Console.WriteLine($"  образец «{t.Title}»: из предмета {t.From} «{Title(t.From)}», {(t.Drink ? "питьё" : "еда")}, жира +{t.Fat:0.#} %");
                    return 0;
                }
                if (what == "new")
                {
                    var like = o.Arg(4, "образец");
                    var template = FoodTemplate.All.FirstOrDefault(t => t.Title.Equals(like, StringComparison.CurrentCultureIgnoreCase) || Eck.Core.Language.Tongue.T(t.Title).Equals(like, StringComparison.CurrentCultureIgnoreCase)) ??
                        throw new ArgumentException($"Образца «{like}» нет: {string.Join(", ", FoodTemplate.All.Select(t => $"«{t.Title}»"))}");
                    var made = template.Add(changed!, globals, edits);
                    edits.Save(changed!);
                    Console.WriteLine($"Свой предмет {made.Id} «{edits.TitleOf(made.Id)}»: {(template.Drink ? "питьё" : "еда")}, жира +{template.Fat:0.#} %. В уровень — eck items place.");
                    return 0;
                }
                uint id = Number(3);
                if (db.Part(id, RdbPart.Item) == null)
                    throw new ArgumentException($"Предмета {id} нет");
                var how = o.Arg(4, "сытность или нет");
                edits.SetFood(id, Title(id), how is "нет" or "no" ? null : new ItemFood { Fat = float.Parse(how, CultureInfo.InvariantCulture), Drink = o.Has("drink") });
                edits.Save(changed!);
                Console.WriteLine(edits.FoodOf(id) is { } food ? $"{id} {Title(id)}: {(food.Drink ? "питьё" : "еда")}, жира +{food.Fat:0.#} %" : $"{id} {Title(id)}: не еда");
                return 0;
            }
            case "own":
            {
                var edits = ItemEdits.Load(changed!);
                if (o.Positional.Count < 4)
                {
                    if (edits.OwnCount == 0)
                        Console.WriteLine("Своих предметов в проекте нет. Сделать: eck items new <проект> <номер> \"<название>\"");
                    foreach (var item in edits.Own ?? [])
                        Console.WriteLine(About(item));
                    return 0;
                }
                var own = Mine(edits, Number(3));
                if (o.Get("model") is { } model)
                {
                    if (model == "game")
                        own.Model = null;
                    else
                    {
                        if (ItemEdits.CannotHaveModel(db, own) is { } why)
                            throw new ArgumentException(why);
                        var set = OwnModels.Load(changed!);
                        own.Model = (set.Find(model) ?? set.Models.FirstOrDefault(m => m.Title.Equals(model, StringComparison.CurrentCultureIgnoreCase)))?.Name
                            ?? game.FindEntry(new AssetPath(LevelObjects.Library, model))?.Name
                            ?? throw new ArgumentException($"Модели «{model}» нет ни среди своих моделей проекта (eck own list), ни в Objects.rpk игры");
                    }
                }
                if (o.Get("kind") is { } kind)
                {
                    if (db.Part(own.Id, RdbPart.Weapon) == null)
                        throw new ArgumentException($"«{Title(own.Id)}» — не оружие");
                    uint code = 0;
                    if (kind != "game" && !(kind.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                            ? uint.TryParse(kind[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code) : uint.TryParse(kind, NumberStyles.Integer, CultureInfo.InvariantCulture, out code)) ||
                        kind != "game" && WeaponKinds.All.All(k => k.Code != code))
                        throw new ArgumentException($"Типа «{kind}» нет — список: eck items kinds");
                    own.Kind = kind == "game" ? null : code;
                }
                if (o.Get("draw") is { } draw)
                {
                    if (draw == "game")
                        own.Look = null;
                    else if (db.Model(own.From) is { } assembled && assembled.StartsWith('@') && db.Part(own.From, RdbPart.Weapon) is { } part && FactoryRecipe.Load(game, assembled) is { } recipe)
                        own.LookBytes = ThingLook.Drawn(recipe, part, uint.Parse(draw, CultureInfo.InvariantCulture));
                    else
                        throw new ArgumentException($"«{Title(own.Id)}» не собран из деталей — набора деталей у него нет");
                }
                edits.Save(changed!);
                Console.WriteLine(About(own));
                return 0;
            }
            case "remove":
            {
                var edits = ItemEdits.Load(changed!);
                var own = Mine(edits, Number(3));
                var uses = ItemEdits.UsesOf(game, changed!, own.Id);
                if (uses.Count > 0)
                    throw new ArgumentException($"«{Title(own.Id)}» есть в уровнях: {string.Join(", ", uses)}. Сначала уберите его оттуда.");
                edits.RemoveOwn(own.Id);
                edits.Save(changed!);
                Console.WriteLine($"Свой предмет {own.Id} «{Title(own.Id)}» убран из проекта, прежний items.json — в backups");
                return 0;
            }
            case "place":
            {
                uint id = Number(3);
                if (db.Part(id, RdbPart.Item) == null)
                    throw new ArgumentException($"Предмета {id} нет");
                var level = o.Get("level") is { } l ? new AssetPath("Resource.rpk", l.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? l : l + ".rfc") : StartRoomLevel.ProjectSource;
                var at = (o.Get("at") ?? throw new ArgumentException("Нужно --at x,y,z")).Split(',').Select(v => float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
                if (at.Length != 3)
                    throw new ArgumentException("--at — три числа через запятую: x,y,z (см)");
                float turn = o.Get("turn") is { } d ? float.Parse(d, NumberStyles.Float, CultureInfo.InvariantCulture) : 0;
                var bytes = changed!.FindLevel(level) is { } entry ? File.ReadAllBytes(changed.LevelPath(entry))
                    : StartRoomLevel.IsProjectSource(level) ? StartRoomLevel.EditableFile(game, globals) : game.Read(level);
                var doc = new LevelDocument(level, bytes);
                doc.AddInstance(id, Matrix4x4.CreateRotationY(turn * MathF.PI / 180f) * Matrix4x4.CreateTranslation(at[0], at[1], at[2]), Title(id));
                changed.SaveLevel(level, doc.Write(), (changed.FindLevel(level)?.Edits ?? 0) + 1);
                Console.WriteLine($"«{Title(id)}» ({id}) — в {level.Entry}, точка ({at[0]:0.#}, {at[1]:0.#}, {at[2]:0.#}). В игре — eck playtest --project" +
                                  (StartRoomLevel.IsProjectSource(level) ? " --start-room" : ""));
                return 0;
            }
            case "show":
            {
                uint id = Number(2);
                var record = db.Record(id) ?? throw new ArgumentException($"Предмета {id} нет в objdb.rdb");
                var edits = o.Get("project") is { } dir ? ItemEdits.Load(EckProject.Load(dir)) : null;
                Console.WriteLine($"{id}: {Title(id)} — {ItemStats.KindOf(record)}, модель {db.Model(id) ?? "—"}, шаблон «{db.Name(id)}»");
                if (edits?.OwnOf(id) is { } mineOwn)
                    Console.WriteLine($"  свой предмет проекта, сделан из «{Title(mineOwn.From)}» ({mineOwn.From})");
                if (db.Part(id, RdbPart.Weapon) is { } weapon)
                    Console.WriteLine($"  тип: {WeaponKinds.Title(WeaponKinds.Of(weapon))}");
                if (ItemCatalog.Description(globals, id) is { } about)
                    Console.WriteLine($"  описание: {about.Replace("\r\n", " / ")}");
                if (edits?.TitleOf(id) is { } ownTitle)
                    Console.WriteLine($"  → в проекте название «{ownTitle}»");
                if (edits?.DescriptionOf(id) is { } ownText)
                    Console.WriteLine($"  → в проекте описание «{ownText.Replace("\r\n", " / ")}»");
                var stats = ItemStats.Of(record).ToList();
                if (stats.Count == 0)
                    Console.WriteLine("  полей для правки нет");
                foreach (var st in stats)
                {
                    int now = ItemStats.ReadShown(record, st)!.Value;
                    var mine = edits?.Get(id, st.Key);
                    Console.WriteLine($"  {st.Key,-12} {st.Label,-30} {now,6}" + (mine != null ? $"  → в проекте {mine}" : ""));
                }
                return 0;
            }
            case "set":
            {
                var project = changed!;
                uint id = Number(3);
                var key = o.Arg(4, "поле");
                var text = o.Arg(5, "число или game");
                var record = db.Record(id) ?? throw new ArgumentException($"Предмета {id} нет в objdb.rdb");
                if (key is "name" or "description")
                {
                    if (db.Part(id, RdbPart.Item) is not { Length: >= 28 })
                        throw new ArgumentException($"У записи {id} нет части предмета — названия у неё нет");
                    var own = text == "game" ? null : text;
                    var texts = ItemEdits.Load(project);
                    if (key == "name")
                        texts.SetTitle(id, Title(id), own);
                    else
                        texts.SetDescription(id, Title(id), own);
                    texts.Save(project);
                    Console.WriteLine($"{id} {Title(id)}: {(key == "name" ? "название" : "описание")} = {(own != null ? $"«{own}»" : "как в игре")}; в проекте правок {texts.Count}" +
                                      (own != null && GameText.HasRussian(own) ? RussianLetters.Problem(game) is { } dark ? $" ({dark})" : " (русские буквы в копии рисует комплект)" : ""));
                    return 0;
                }
                var stat = ItemStats.Find(key) ?? throw new ArgumentException($"Нет поля «{key}»: {string.Join(", ", ItemStats.All.Select(x => x.Key))}");
                int game0 = ItemStats.ReadShown(record, stat) ?? throw new ArgumentException($"У предмета {id} нет поля «{stat.Label}»");
                int? value = text == "game" ? null : int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
                if (value == game0)
                    value = null;
                var edits = ItemEdits.Load(project);
                edits.Set(id, Title(id), key, value);
                edits.Save(project);
                Console.WriteLine($"{id} {Title(id)}: {stat.Label} = {value?.ToString() ?? $"как в игре ({game0})"}; в проекте правок {edits.Count}");
                return 0;
            }
            default:
            {
                var filter = command;
                int n = 0;
                foreach (var item in ItemCatalog.List(globals))
                {
                    if (filter != null && !item.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                       && !(item.Template ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Console.WriteLine($"{item.Id,6}  {item.Kind,-8} {item.Title,-28} {item.Value,6}");
                    n++;
                }
                Console.WriteLine($"Предметов: {n}");
                return 0;
            }
        }
    }

    private static string CopyOf(Options o)
    {
        var dir = Path.GetFullPath(o.Arg(2, "папка копии"));
        return ModInstaller.ReadCopy(dir) != null ? dir : throw new ArgumentException("В этой папке нет копии игры с модами: " + dir);
    }

    private static int Mod(Options o)
    {
        switch (o.Positional.ElementAtOrDefault(1))
        {
            case "build":
            {
                using var game = OpenGame(o);
                var project = EckProject.Load(o.Arg(2, "проект"));
                var requires = o.All("requires").Count > 0
                    ? o.All("requires").Select(f => ModRequirement.Of(ModPackage.Open(f).Manifest)).ToList()
                    : project.ModRequires ?? [];
                var info = new ModInfo(o.Get("name") ?? project.Name, o.Get("author") ?? "", o.Get("version") ?? "1.0", o.Get("description") ?? "",
                    requires) { NameEn = o.Get("name-en") };
                var file = o.Positional.ElementAtOrDefault(3) ?? Path.Combine(project.BuildDirectory, ModBuilder.DefaultFileName(info));
                // ТЗ §13.3: check the project, its resources and errors first
                if (!o.Has("no-check"))
                {
                    var check = ProjectCheck.Run(game, project);
                    foreach (var issue in check.Ordered.Where(i => i.Severity != CheckSeverity.Info))
                        Console.WriteLine(issue);
                    Console.WriteLine("Проверка проекта: " + check.Summary);
                    project.Note($"Проверка проекта перед сборкой мода: {check.Summary}");
                    if (check.Errors > 0)
                    {
                        Console.Error.WriteLine("Мод не собран: проверка проекта нашла ошибки (выше). Исправьте их или соберите с --no-check.");
                        return 1;
                    }
                }
                var content = ModBuilder.Collect(game, project, o.Has("start-room"), o.Has("opponent"));
                var res = ModBuilder.Build(game, project.Id, info, content, file);
                Console.WriteLine($"Мод {res.Manifest.Title}: {res.File} ({res.Bytes:N0} байт)");
                project.Note($"Мод собран: {res.Manifest.Title}, {Path.GetFileName(res.File)} ({res.Bytes:N0} байт)");
                foreach (var line in res.Manifest.Lines)
                    Console.WriteLine("  • " + line);
                foreach (var n in res.Notes)
                    Console.WriteLine("  ! " + n);
                if (res.Manifest.Requires is { Count: > 0 } needs)
                    Console.WriteLine("Требует: " + string.Join(", ", needs.Select(r => r.Title)) + " — игрок добавляет их в установщик вместе с ним.");
                Console.WriteLine("Файлов игры в моде нет — его можно раздавать. Игроку нужен «Установщик модов Exanima».");
                return 0;
            }
            case "info":
            {
                var mod = ModPackage.Open(o.Arg(2, "файл мода"));
                var others = o.Positional.Skip(3).Select(ModPackage.Open).ToList();
                var m = mod.Manifest;
                Console.WriteLine($"Мод {m.Title}" + (m.Author.Length > 0 ? $", автор {m.Author}" : "") + $"; комплект {m.KitVersion}, игра {m.Game.Version}");
                // (its author's words: in English whole or not at all)
                if (m.Description.Length > 0)
                    foreach (var line in Eck.Core.Language.Tongue.Whole(m.Description).Split('\n'))
                        Console.WriteLine(Eck.Core.Language.Tongue.English ? Eck.Core.Language.Tongue.Own(line) : line);
                foreach (var line in mod.Lines)
                    Console.WriteLine("  • " + line);
                if (m.Requires is { Count: > 0 })
                    Console.WriteLine("Требует: " + string.Join(", ", m.Requires.Select(r => r.Title)));
                using var game = OpenGame(o);
                var plan = ModInstaller.Plan(game, [mod, ..others]);
                foreach (var w in plan.Warnings)
                    Console.WriteLine("  ! " + w);
                foreach (var p in plan.Problems)
                    Console.WriteLine("  ✕ " + p);
                Console.WriteLine(plan.CanInstall ? "К этой игре подходит." : "Так не ставится — причины выше.");
                return plan.CanInstall ? 0 : 2;
            }
            case "install":
            {
                var dir = Path.GetFullPath(o.Arg(2, "папка копии"));
                var files = o.Positional.Skip(3).ToList();
                if (files.Count == 0 && !o.Has("plain"))
                    throw new ArgumentException("Не указан файл мода (копия без модов — ключ --plain). Справка: eck help");
                var mods = files.Select(ModPackage.Open).ToList();
                // (what every copy had till 0.9.78: --no-network, --no-saves — without)
                var usual = Directory.CreateTempSubdirectory("eck-kit-").FullName;
                bool alone = mods.All(m => ModShelf.FeatureOf(m.Manifest) != null);
                mods.InsertRange(0, KitMods.Usual.Where(f => !o.Has("no-" + f) && mods.All(m => ModShelf.FeatureOf(m.Manifest) != f)).Select(f => ModPackage.Open(KitMods.Write(f, usual))).ToList());
                using var game = OpenGame(o);
                Dictionary<string, string>? ini = o.Has("window")
                    ? new() { ["Fullscreen"] = "0", ["WindowWidth"] = "1280", ["WindowHeight"] = "720", ["Volume"] = "0", ["Music"] = "0" }
                    : null;
                var res = ModInstaller.Install(game, mods, dir, new ModInstallOptions(Ini: ini, Progress: new Progress<string>(Console.WriteLine))
                {
                    Plain = o.Has("plain"), Words = alone, Helper = o.Get("helper") ?? ModShelf.FindHelper(),
                });
                Console.WriteLine($"Копия игры с модами: {res.Directory}");
                foreach (var m in res.Info.Mods)
                {
                    Console.WriteLine($"  {m.Name} {m.Version}");
                    foreach (var line in m.Changes)
                        Console.WriteLine("    • " + line);
                }
                foreach (var w in res.Warnings)
                    Console.WriteLine("  ! " + w);
                Console.WriteLine($"  пересобраны: {string.Join(", ", res.Copy.Rebuilt)}; " +
                                  (res.Copy.HardLinks ? "остальные пакеты — ссылки на файлы игры" : "остальные пакеты скопированы"));
                Console.WriteLine($"  играть: {Path.Combine(res.Directory, GameInstall.ExeName)} (свои сохранения — в папке Userdata копии)");
                if (o.Has("run"))
                {
                    using var p = ModInstaller.Launch(res.Directory);
                    Console.WriteLine($"Игра запущена, PID {p.Id}");
                }
                return 0;
            }
            case "remove":
            {
                var said = ModInstaller.Remove(Path.GetFullPath(o.Arg(2, "папка копии")), keepSaves: !o.Has("delete-saves"));
                Console.WriteLine(said);
                return 0;
            }
            case "game":
            {
                var project = EckProject.Load(o.Arg(2, "проект"));
                using var game = OpenGame(o);
                var build = new GameBuildOptions(new ModInfo(o.Get("name") ?? project.Name, o.Get("author") ?? "", o.Get("version") ?? "1.0", o.Get("description") ?? "", project.ModRequires) { NameEn = o.Get("name-en") },
                    Path.GetFullPath(o.Arg(3, "папка игры, которая получится")))
                {
                    StartLevel = o.Has("start-room"), Opponent = o.Has("opponent"), Others = o.Positional.Skip(4).ToList(), Kit = KitMods.All.Where(f => !o.Has("no-" + f)).ToList(), Helper = o.Get("helper"), Words = project.ModWords != false,
                    Ini = o.Has("window") ? new Dictionary<string, string> { ["Fullscreen"] = "0", ["WindowWidth"] = "1280", ["WindowHeight"] = "720", ["Volume"] = "0", ["Music"] = "0" } : null,
                };
                var made = GameBuild.Make(game, project, build, new Progress<string>(Console.WriteLine));
                Console.WriteLine($"Игра {(made.Anew ? "обновлена" : "собрана")} за {made.Took.TotalSeconds:0} с: {made.Game.Directory}");
                foreach (var m in made.Game.Info.Mods)
                    Console.WriteLine($"  {m.Name} {m.Version}: {string.Join("; ", m.Changes)}");
                if (made.Mod is { } file)
                    Console.WriteLine($"  файл мода для друзей: {file.File}");
                foreach (var w in made.Notes)
                    Console.WriteLine("  ! " + w);
                if (o.Has("run"))
                {
                    using var p = ModInstaller.Launch(made.Game.Directory);
                    Console.WriteLine($"Игра запущена, PID {p.Id}");
                }
                return 0;
            }
            case "kit":
            {
                var folder = Path.GetFullPath(o.Arg(2, "папка"));
                foreach (var feature in KitMods.All)
                    Console.WriteLine($"{KitMods.Write(feature, folder)}: {KitMods.About(feature)}");
                return 0;
            }
            case "list":
            {
                var refused = new List<string>();
                var shelf = ModShelf.List(CopyOf(o), refused);
                foreach (var m in shelf.Mods)
                    Console.WriteLine($"{(m.On ? "[x]" : "[ ]")} {(m.In ? "стоит   " : "не стоит")}  {m.Shown}{(m.Author.Length > 0 ? $", {m.Author}" : "")}  {m.Id}  {m.File}");
                foreach (var r in refused)
                    Console.WriteLine("  ✕ " + r);
                int waiting = shelf.Mods.Count(m => m.Way == ShelfWay.Rebuild && m.On != m.In);
                Console.WriteLine($"Модов: {shelf.Mods.Count}; отпечаток для сетевой игры {shelf.Print:x8}" + (waiting > 0 ? $"; ждут пересборки: {waiting} (eck mod apply)" : "") +
                                  (shelf.Helper == null ? "; программы сборки в копии нет" : ""));
                return 0;
            }
            case "switch":
            {
                var state = o.Arg(4, "on или off");
                if (state is not ("on" or "off"))
                    throw new ArgumentException("Последнее слово — on или off");
                var m = ModShelf.Switch(CopyOf(o), o.Arg(3, "мод"), state == "on") ?? throw new ArgumentException($"Мода «{o.Arg(3, "мод")}» в этой копии нет: eck mod list");
                Console.WriteLine($"{m.Shown}: {(m.On ? "включён" : "выключен")}" + (m.On != m.In ? " — вступит после eck mod apply" : ""));
                return 0;
            }
            case "apply":
            {
                var res = ModShelf.Apply(CopyOf(o), new Progress<string>(Console.WriteLine));
                Console.WriteLine($"Копия собрана заново: {(res.Info.Mods.Count > 0 ? string.Join(", ", res.Info.Mods.Select(m => $"{m.Name} {m.Version}")) : "без модов")}");
                foreach (var w in res.Warnings)
                    Console.WriteLine("  ! " + w);
                if (o.Has("run"))
                {
                    using var p = ModInstaller.Launch(res.Directory);
                    Console.WriteLine($"Игра запущена, PID {p.Id}");
                }
                return 0;
            }
            default:
                throw new ArgumentException("eck mod build | info | install | game | kit | list | switch | apply | remove. Справка: eck help");
        }
    }

    private static int Playtest(Options o)
    {
        var dir = Path.GetFullPath(o.Arg(1, "папка"));
        using var game = OpenGame(o);
        var levels = new List<BuiltLevel>();
        var abilities = new List<OwnAbility>();
        EckProject? project = null;
        if (o.Get("project") is { } projectDir)
        {
            project = EckProject.Load(projectDir);
            var scenes = project.Scenes;
            if (o.Get("scene") is { } sceneArg)
                scenes = [project.FindScene(sceneArg) ?? throw new ArgumentException($"В проекте нет сцены «{sceneArg}»")];
            levels = LevelPlaytest.Build(game, project, scenes);
            // levels edited in the editor (levels/*.rfc) go in too, unless one scene was asked for
            if (o.Get("scene") == null)
                LevelPlaytest.AddProjectLevels(project, levels);
            // the project's changes to the game's items (items/items.json) — a changed objdb.rdb (+ objstrings.rdb with own texts)
            levels.AddRange(ItemEdits.Build(game, project));
            // the project's physics (physics/edits.json) — changed copies of the game's models
            var physicsProblems = new List<string>();
            levels.AddRange(PhysicsEdits.BuildModels(game, project, physicsProblems));
            foreach (var s in physicsProblems)
                Console.WriteLine("Физика: " + s);
            // the project's own pictures in place of game textures (textures/edits.json)
            var textureProblems = new List<string>();
            levels.AddRange(TextureEdits.BuildTextures(game, project, textureProblems));
            foreach (var s in textureProblems)
                Console.WriteLine("Текстура не взята: " + s);
            // the project's own sounds in place of the game's (sounds/edits.json)
            var soundProblems = new List<string>();
            levels.AddRange(SoundEdits.BuildSounds(game, project, soundProblems));
            foreach (var s in soundProblems)
                Console.WriteLine("Звук не взят: " + s);
            // the project's own models and their pictures (models/models.json)
            var modelProblems = new List<string>();
            levels.AddRange(OwnModels.BuildModels(game, project, modelProblems));
            foreach (var s in modelProblems)
                Console.WriteLine("Своя модель: " + s);
            // the project's characteristics of races (characters/races.json)
            var raceProblems = new List<string>();
            levels.AddRange(RaceStats.Build(game, project, withExe: true, raceProblems));
            foreach (var s in raceProblems)
                Console.WriteLine("Расы: " + s);
            // the project's power trees (powers/*.pwr) and its own abilities in them (abilities/*.json)
            var abilityProblems = new List<string>();
            abilities = AbilityEdits.AddTo(game, project, levels, abilityProblems);
            foreach (var s in abilityProblems)
                Console.WriteLine("Способности: " + s);
            foreach (var l in levels)
                Console.WriteLine($"В копию: {l.Target} ← {l.SceneFile}");
            bool room = project.FindLevel(StartRoomLevel.ProjectSource) != null;
            if (levels.Count == 0 && !(room && o.Has("start-room")))
                Console.WriteLine(room ? "В проекте только стартовая комната — она идёт в копию с --start-room"
                    : "В проекте нет уровней — копия собирается без изменений");
        }
        var startPatches = new List<ExePatch>();
        // which way the standing character looks: as the project keeps it, --look x,z, else as the game's own camera stands
        var startLook = System.Numerics.Vector3.Zero;
        var startsIn = o.Has("island") ? StartLevels.Island : StartRoomLevel.ProjectSource;
        if (o.Has("island"))
            project = Eck.Core.Levels.Island.IslandStore.With(game, LevelObjects.Globals.Load(game), project, t => Console.WriteLine("Остров собирается: " + t));
        if (o.Has("start-room") || o.Has("island"))
        {
            if (levels.Any(l => l.Target.Equals(StoryStart.Level)))
                throw new ArgumentException("Сцена проекта уже заменяет exanima01 — стартовую комнату поставить некуда");
            var stands = LevelStarts.Find(project, startsIn);
            startPatches.AddRange(StartPoint.TestLevel(stands?.Feet));
            startLook = stands?.Front ?? startLook;
            // the project's edited room (levels/startroom.rfc) when it has one
            var room = LevelPlaytest.StartRoomFrom(game, LevelObjects.Globals.Load(game), project, opponent: !o.Has("no-opponent"), source: startsIn);
            levels.Add(room.ToBuiltLevel());
            Console.WriteLine($"{(StartLevels.IsIsland(startsIn) ? "Остров" : "Стартовая комната")}{(project?.FindLevel(startsIn) is { Edits: > 0 } ? " (правка проекта)" : "")} " +
                              $"вместо {StoryStart.Level}: объектов {room.Objects.Count}" +
                              (room.Opponent is { } enemy ? $", противник {enemy.Name}" : ", без противника"));
            foreach (var n in room.Notes)
                Console.WriteLine("  " + n);
        }
        if (o.Has("facility"))
        {
            if (levels.Any(l => l.Target.Equals(StoryStart.Level)))
                throw new ArgumentException("exanima01 уже заменён (сцена проекта или стартовая комната) — тестовый уровень поставить некуда");
            var facility = TestFacilityLevel.Build(game, LevelObjects.Globals.Load(game),
                new TestFacilityOptions(Creatures: !o.Has("no-creatures"), Lights: !o.Has("no-lights")));
            levels.Add(facility.ToBuiltLevel());
            startPatches.AddRange(StartPoint.TestLevel());
            Console.WriteLine($"Тестовый уровень «{TestFacilityLevel.Title}» вместо {StoryStart.Level}: объектов {facility.Objects.Count}, " +
                              $"существ {facility.Creatures.Count}");
            foreach (var n in facility.Notes)
                Console.WriteLine("  " + n);
        }
        if (o.Get("level") is { } levelArg)
        {
            // «start in this level»: the level in place of exanima01, the new game starts at --at (StartPoint)
            if (levels.Any(l => l.Target.Equals(StoryStart.Level) || l.Target.Equals(StoryStart.Terrain)))
                throw new ArgumentException("exanima01 уже заменён (сцена проекта, стартовая комната или тестовый уровень) — уровень для начала поставить некуда");
            AssetPath source;
            byte[] data;
            string from;
            if (File.Exists(levelArg))
            {
                data = File.ReadAllBytes(levelArg);
                source = new AssetPath("Resource.rpk", Path.GetFileName(levelArg));
                from = Path.GetFileName(levelArg);
            }
            else
            {
                source = AssetPath.TryParse(levelArg, out var p) ? p : new AssetPath("Resource.rpk", levelArg.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? levelArg : levelArg + ".rfc");
                if (project?.FindLevel(source) is { } edited && File.Exists(project.LevelPath(edited)))
                {
                    data = File.ReadAllBytes(project.LevelPath(edited));
                    from = edited.File;
                }
                else
                {
                    data = game.Read(source);
                    from = source.ToString();
                }
            }
            var atText = o.Get("at") ?? throw new ArgumentException("Нужно --at x,y,z — точка начала в уровне (см)");
            var parts = atText.Split(',', ';').Select(t => float.Parse(t.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (parts.Length != 3)
                throw new ArgumentException("--at: три числа через запятую, например 8100,0,3920");
            var at = new System.Numerics.Vector3(parts[0], parts[1], parts[2]);
            var objects = LevelObjects.Read(RfcReader.Parse(data), LevelObjects.Globals.Load(game));
            bool ownTorches = StartPoint.HasStartTorchModel(objects);
            bool torch = !o.Has("no-torch") && !ownTorches;
            levels.AddRange(StartPoint.InPlaceOfFirst(game, source, data, from));
            startPatches.AddRange(StartPoint.Patches(at, torch));
            Console.WriteLine($"Начало новой игры: уровень {source} ({from}) вместо {StoryStart.Level}, точка ({at.X:0}, {at.Y:0}, {at.Z:0}); " +
                              (torch ? "факел начала рядом" : ownTorches ? "без факела начала (в уровне свои TorchA02)" : "без факела начала") +
                              "; Деррина нет");
        }
        // the ground of the levels, where the project has changed it (levels/*.ground, 0.9.70)
        // from the newest save of this copy (0.9.68): the levels it has been in keep the ground they had then
        var goOn = o.Has("go-on") ? CopySaves.List(dir).FirstOrDefault() ?? throw new ArgumentException($"В копии {dir} нет сохранений") : null;
        List<string> groundProblems = [], oldGround = [];
        var grounds = LevelGrounds.AddTo(game, project, levels, groundProblems, goOn, oldGround);
        foreach (var s in groundProblems)
            Console.WriteLine("Земля: " + s);
        if (oldGround.Count > 0)
            Console.WriteLine($"Земля прежняя, как у сохранения: {string.Join(", ", oldGround)}");
        if (project != null)
        {
            // the project's talks (talks/*.json) and who in the levels is a foe or a friend to the player — a changed charroles.rdb
            var talkProblems = new List<string>();
            foreach (var l in TalkEdits.Build(game, project, talkProblems, levels))
            {
                levels.Add(l);
                Console.WriteLine($"В копию: {l.Target} ← {l.Title}");
            }
            foreach (var s in talkProblems)
                Console.WriteLine("Разговоры: " + s);
        }
        if (o.Has("quick"))
        {
            if (o.Get("look") is { } lookText)
            {
                var xz = lookText.Split(',', ';').Select(t => float.Parse(t.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (xz.Length != 2)
                    throw new ArgumentException("--look: два числа через запятую (x,z) — куда смотрит персонаж, например 0,-1");
                startLook = new System.Numerics.Vector3(xz[0], 0, xz[1]);
            }
            startPatches.AddRange(StartPoint.Facing(startLook));
        }
        var costSkipped = new List<string>();
        var costs = project != null ? PowerEdits.BuildCosts(project, costSkipped) : [];
        costs.AddRange(startPatches);
        foreach (var s in costSkipped)
            Console.WriteLine("Стоимость силы не взята: " + s);
        if (project != null)
        {
            var aiProblems = new List<string>();
            var ai = AiEngineSettings.Build(project, aiProblems);
            if (ai.Count > 0)
                Console.WriteLine($"Числа ИИ в exe копии: {AiEngineSettings.Describe(AiEngineSettings.Load(project))}");
            costs.AddRange(ai);
            foreach (var s in aiProblems)
                Console.WriteLine("Числа ИИ не взяты: " + s);
            var worldProblems = new List<string>();
            var world = WorldPhysics.Build(project, worldProblems);
            if (world.Count > 0)
                Console.WriteLine($"Физика мира в exe копии: {WorldPhysics.Describe(WorldPhysics.Load(project))}");
            costs.AddRange(world);
            foreach (var s in worldProblems)
                Console.WriteLine("Физика мира не взята: " + s);
            costs.AddRange(RaceStats.BuildPatches(project));
        }
        // a game together (0.9.66): --together host, or the address of the host. Both must have the same levels and things: the editor takes them at the same place of its work
        TogetherOptions? together = null;
        uint content = 0;
        if (o.Get("together") is { } way)
        {
            (string Host, int Port)? to = way.Equals("host", StringComparison.OrdinalIgnoreCase) ? null : TogetherFile.Parse(way) ?? throw new ArgumentException($"«{way}» — не адрес: нужно host или вроде 192.168.1.5");
            together = new TogetherOptions(to == null, to?.Host ?? (o.Has("this-computer") ? TogetherFile.ThisComputer : ""), to?.Port ?? TogetherFile.DefaultPort, o.Get("name") ?? TogetherFile.DefaultName);
            content = TogetherFile.Content(levels);
            costs.Add(TogetherFile.AnotherGame);
            Console.WriteLine(together.Host ? $"Игра вместе: хозяин, порт {together.Port} (уровень и мод {content:X8})" : $"Игра вместе: гость у {together.Address}:{together.Port} (уровень и мод {content:X8})");
        }
        // floors of one's own higher than the level lets people walk: the level is made higher (0.9.48)
        foreach (var s in LevelHeights.Fit(game, levels).Concat(DoorwayPieces.Open(game, levels)))
            Console.WriteLine(s);
        // events of the levels of the project's own (rules/*.json), where their levels stand in the copy
        string events = "";
        if (project != null)
        {
            var eventProblems = new List<string>();
            events = RuleEdits.AddTo(game, project, levels, eventProblems);
            foreach (var s in eventProblems)
                Console.WriteLine("События: " + s);
            if (events.Length > 0)
                Console.WriteLine($"Свои события в копию: {events.Split('\n').Count(l => l.StartsWith("event ", StringComparison.Ordinal))}");
        }
        // another's body and the bars of health (0.9.55): --bodies; --as <number of a creature> — the player begins in its body; --view — with which view the level begins (0.9.72)
        PlayOptions? play = null;
        if (o.Has("bodies") || o.Get("as") != null || o.Get("view") != null)
        {
            play = together != null ? new PlayOptions(Bodies: false, Bars: !o.Has("no-bars"), BarsKey: true, Time: true) : new PlayOptions(Bars: !o.Has("no-bars"), BarsKey: true, Time: true, Save: true, As: o.Get("as") is { } whose ? Convert.ToUInt32(whose, 16) : 0);
            play = play with { View = true, First = o.Get("view") is { } seen ? Enum.TryParse<PlayView>(seen, true, out var first) ? first : throw new ArgumentException("--view: game, behind или eyes") : PlayView.Game };
            Console.WriteLine("Вселяться в существ (B), полоски здоровья (H), вид из-за плеча и из глаз (G), замедлить время (N, M), сохранить игру (F5, F9)" + (play.As != 0 ? $", начало — в теле {play.As:X}" : "") +
                              (play.First switch { PlayView.Behind => ", начало — вид из-за плеча", PlayView.Eyes => ", начало — вид из глаз", _ => "" }));
        }
        // the game speaks Russian, or English when the player chooses it in its settings (0.9.59): with the module, unless --no-words; --english — English at first
        byte[]? words = null;
        if ((o.Has("runtime") || play != null) && !o.Has("no-words"))
        {
            words = Eck.Core.Language.GameWords.ForCopy(game, levels, o.Has("english") ? Eck.Core.Language.GameLanguage.English : Eck.Core.Language.GameLanguage.Russian, out var silent);
            Console.WriteLine(words != null ? "Игра в копии на русском: язык меняется в её настройках" : "Перевод комплекта в копию не положен: " + silent);
        }
        // the project's character (characters/hero.json): the module dresses him where a new story begins
        var hero = Hero.Load(project);
        if (hero != null)
            Console.WriteLine($"Персонаж из проекта{(o.Has("quick") ? "" : " (тело и имя — из окна игры)")}: {Hero.Describe(hero, Hero.ThingsOf(game, levels), o.Has("quick"))}");
        // how his body grows, and what can be eaten (characters/body.json, items/items.json; 0.9.64): with the module, unless --no-body
        var body = project != null && (o.Has("runtime") || play != null) && !o.Has("no-body") ? BodyRules.Load(project) : null;
        var foods = body is { Grows: true } ? BodyRules.Foods(ItemEdits.Load(project!), Hero.ThingsOf(game, levels), id => ItemCatalog.Title(LevelObjects.Globals.Load(game), id)) : [];
        if (body is { Grows: true })
            Console.WriteLine($"Развитие тела: {body.Describe()}; еды и питья: {foods.Count}");
        if (words != null || play != null || body is { Grows: true } || project != null && RussianLetters.Wanted(project))
        {
            var letters = RussianLetters.AddTo(game, levels);
            if (letters.Count > 0)
                Console.WriteLine("Русские буквы: рисует комплект (в шрифте игры их нет)");
            costs.AddRange(letters);
        }
        // one of the fixes alone: what each does in the game (for the developers of the kit)
        if (o.Get("only-fix") is { } onlyFix)
            costs.AddRange(GameFixes.Patches(onlyFix) is { Count: > 0 } alone ? alone : throw new ArgumentException($"Нет исправления «{onlyFix}»: {string.Join(", ", GameFixes.All.Select(f => f.Id))}"));
        // the movements of the project's own that its abilities and events play (motions/*.emc)
        var motionProblems = new List<string>();
        var moduleFiles = AbilityEdits.WithIcons(MotionEdits.With(AbilityEdits.Files(abilities, events, test: true), game, project, motionProblems), game, abilities, a => project == null ? null : AbilityEdits.Picture(project, a));
        foreach (var s in motionProblems)
            Console.WriteLine("Движения: " + s);
        // the sky and the weather over the levels (levels/sky.json, 0.9.69): of the start room, of the level in the place of the first, of the game's own
        bool other = o.Has("start-room") || o.Has("island") || o.Has("facility") || o.Get("level") != null;
        var firstSky = o.Has("start-room") || o.Has("island") ? LevelSkies.Find(project, startsIn) : o.Get("level") is { } over && AssetPath.TryParse(over, out var overPath) ? LevelSkies.Find(project, overPath) : null;
        var skies = LevelSkies.ForGame(project, other, firstSky);
        foreach (var sky in skies)
            Console.WriteLine($"Небо над {Path.GetFileNameWithoutExtension(sky.Level)}: {sky.Sky.Describe()}");
        // traders of the levels (trade/traders.json, 0.9.72)
        var tradeProblems = new List<string>();
        var traders = TradeEdits.ForCopy(game, project, levels, tradeProblems, told: o.Has("told"));
        foreach (var s in tradeProblems)
            Console.WriteLine("Торговцы: " + s);
        if (traders != null)
        {
            Console.WriteLine("Торговцы в копию: " + TradeEdits.Load(project).Levels.Sum(l => l.Traders.Count));
            // (a double click begins the trade: the module's part that hears it)
            play ??= new PlayOptions(Bodies: false, Bars: false);
        }
        if (goOn != null)
            Console.WriteLine($"С сохранения {goOn.File}: {goOn.Time:dd.MM HH:mm:ss}, уровень {goOn.Level}, сыграно {goOn.Seconds / 60} мин {goOn.Seconds % 60} с");
        // (or the whole game with its menu)
        // (as the editor names what stands in the place of the first level: the places for the saves of its games and of these are the same)
        var saves = (goOn != null ? goOn.Of ?? new SavesOf(false, "Story") : o.Has("whole") ? new SavesOf(true)
            : new SavesOf(false, o.Has("start-room") ? "Room" : o.Has("facility") ? "Facility" : o.Get("level") != null ? "Here" : "Story", o.Get("level"))) with { Grounds = grounds };
        saves = saves with { Project = saves.Project ?? project?.Id };
        var res = PlaytestBuilder.Prepare(game.Install, dir, new PlaytestOptions(Full: o.Has("fullscreen"), GoOn: goOn, Saves: o.Has("quick") || o.Has("whole") ? saves : null, Mute: !o.Has("sound"), QuickStart: o.Has("quick"),
                                              FixedCamera: o.Has("fixed-camera"), ExePatches: costs, Fixes: !o.Has("no-fixes") && o.Get("only-fix") == null,
                                              Files: OpenLevels.With(TogetherFile.With(TradeEdits.With(WaterMap.With(LevelSkies.With(BodyRules.With(Hero.With(Eck.Core.Language.GameWords.With(PlayFile.With(moduleFiles, game, play), words), hero, o.Has("quick"),
                                                  hero == null ? null : Hero.ThingsOf(game, levels)), body, foods, trial: true), LevelSkies.Text(skies)), WaterMap.FileOf(game, levels)), traders), together, content), OpenLevels.Text(levels)) is var files && (o.Has("runtime") || play != null) ? SlotsFile.With(files, saves, play is { Save: true }) : files),
                                          LevelPlaytest.Overrides(levels));
        Console.WriteLine($"Тестовая копия: {res.Directory}");
        foreach (var l in levels)
        {
            Console.WriteLine(l.Target.Equals(ItemEdits.Target)
                ? $"  база предметов {l.Target} ← {l.SceneFile} (изменённых предметов {l.Objects})"
                : l.Title != null ? $"  {l.Title}: {l.Target} ← {l.SceneFile}"
                : $"  уровень {l.Target} ← сцена {l.SceneFile} (объектов {l.Objects})");
            foreach (var r in l.RemoveEntries)
                Console.WriteLine($"    из копии убрано: {l.Target.Package}/{r}");
        }
        if (res.Rebuilt.Count > 0)
            Console.WriteLine($"  пересобраны (свои файлы копии): {string.Join(", ", res.Rebuilt)}");
        Console.WriteLine($"  ссылки на пакеты игры: {string.Join(", ", res.Linked)}");
        Console.WriteLine($"  копии файлов: {string.Join(", ", res.Copied)}");
        if (res.SkippedMods.Count > 0)
            Console.WriteLine($"  моды из папки игры не перенесены (копия — чистая игра): {string.Join(", ", res.SkippedMods)}");
        Console.WriteLine("  сохранения и настройки копии — в её папке Userdata (оригинальные не трогаются)");
        if (res.QuickStart)
            Console.WriteLine($"  быстрый старт: Exanima.exe копии изменён, игра начнётся сразу {(goOn != null ? $"с сохранения {goOn.Number}" : "(персонаж «Tester»)")}" +
                              (res.SavesSetAside > 0 ? $"; старые сохранения копии отложены в Userdata\\old_saves ({res.SavesSetAside})" : ""));
        else if (res.QuickStartProblem != null)
            Console.WriteLine("  быстрый старт не сделан: " + res.QuickStartProblem);
        foreach (var f in res.Fixed)
            Console.WriteLine("  исправлена ошибка игры: " + f.Title);
        if (res.ExePatched > 0)
            Console.WriteLine($"  правки Exanima.exe копии (точка начала, стоимость сил, числа ИИ) ({res.ExePatched}: {string.Join("; ", costs.Select(c => c.What))})");
        else if (res.ExePatchProblem != null)
            Console.WriteLine("  Exanima.exe копии НЕ изменён (точка начала, стоимость сил, числа ИИ): " + res.ExePatchProblem);
        if (abilities.Count > 0)
        {
            Console.WriteLine($"  свои способности ({abilities.Count}): {string.Join(", ", abilities.Select(a => $"«{a.Name}» ({a.Identity:X})"))}");
            if (!o.Has("run") && RuntimeModule.KitFile() != null)
                RuntimeModule.PutInto(res.Directory);
        }
        if (o.Has("run"))
        {
            bool runtime = o.Has("runtime") || abilities.Count > 0 || play != null;
            using var p = PlaytestBuilder.Launch(res.Directory, runtime, out var runtimeProblem);
            Console.WriteLine($"Игра запущена, PID {p.Id}");
            if (runtime)
                Console.WriteLine(runtimeProblem == null ? "  модуль игры загружен: позиция персонажа — в " + RuntimeLog.PathOf(res.Directory)
                    : "  модуль игры НЕ загружен: " + runtimeProblem);
            if (o.Get("for") is { } forText)
            {
                if (!double.TryParse(forText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds) || seconds <= 0)
                    throw new ArgumentException("--for: число секунд, например 40");
                var tail = new RuntimeLogTail(RuntimeLog.PathOf(res.Directory));
                var until = DateTime.UtcNow.AddSeconds(seconds);
                string shown = "";
                while (DateTime.UtcNow < until && !p.HasExited)
                {
                    Thread.Sleep(500);
                    if (runtime)
                    {
                        tail.ReadNew(out bool moved);
                        if (moved && tail.State.Position is { } at && $"  персонаж: ({at.X:0}, {at.Y:0}, {at.Z:0})" is var line && line != shown)
                            Console.WriteLine(shown = line);
                    }
                }
                if (!p.HasExited)
                {
                    // only the game this command started (its PID)
                    p.Kill();
                    p.WaitForExit(10000);
                    Console.WriteLine($"Игра закрыта через {seconds:0} с (PID {p.Id})");
                }
                else
                    Console.WriteLine($"Игра закрылась сама, код {p.ExitCode}");
                if (runtime)
                {
                    tail.ReadNew();
                    Console.WriteLine(tail.State.Summary());
                }
                var lines = GameLog.Read(res.Directory);
                Console.WriteLine(GameLog.Summary(lines, p.HasExited ? p.ExitCode : null));
            }
        }
        return 0;
    }

    /// <summary>What the runtime module told in the copy's Userdata\eck_runtime.log.</summary>
    private static int Runtime(Options o)
    {
        var dir = o.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException("Нужна папка тестовой копии");
        var path = RuntimeLog.PathOf(dir);
        var state = RuntimeLog.Read(dir);
        Console.WriteLine(state.Summary());
        if (state.Lines > 0)
        {
            Console.WriteLine($"Журнал модуля: {path} (строк {state.Lines}, версия модуля {state.Version})");
            if (state.Position is { } at)
                Console.WriteLine($"Последняя позиция персонажа: ({at.X:0}, {at.Y:0}, {at.Z:0}) см" + (state.HasPlayer ? "" : "; потом персонажа не стало (меню, загрузка)"));
        }
        var kit = RuntimeModule.KitFile();
        Console.WriteLine(kit == null ? $"В комплекте нет модуля ({RuntimeModule.Folder}\\{RuntimeModule.FileName})"
            : $"Модуль комплекта: {kit}" + (RuntimeModule.Check(kit) is { } bad ? $" — НЕ годится: {bad}" : ""));
        return 0;
    }

    /// <summary>The test level's plan zone by zone; with --out the level file itself (made from the game's data: not for sharing).</summary>
    private static int Facility(Options o)
    {
        using var game = OpenGame(o);
        var facility = TestFacilityLevel.Build(game, LevelObjects.Globals.Load(game),
            new TestFacilityOptions(Creatures: !o.Has("no-creatures"), Lights: !o.Has("no-lights")));
        Console.WriteLine($"{TestFacilityLevel.Title}: сетка {facility.Grid.Width} × {facility.Grid.Height}, объектов {facility.Objects.Count}, " +
                          $"обстановки {facility.Level.Placements.Count()}, существ {facility.Creatures.Count}");
        foreach (var zone in TestFacilityLevel.Zones)
        {
            var r = zone.Room;
            Console.WriteLine($"{zone.Code} — {zone.Title} (клетки {r.Column}…{r.Column + r.Columns - 1} × {r.Row}…{r.Row + r.Rows - 1}): {zone.Purpose}");
            foreach (var g in facility.Plan.Where(p => p.Zone == zone.Code).GroupBy(p => (p.Kind, p.What)))
                Console.WriteLine($"  {g.Key.Kind}: {g.Key.What}{(g.Count() > 1 ? $" ×{g.Count()}" : "")} — " +
                                  string.Join("; ", g.Take(3).Select(p => $"({p.Position.X:F0}, {p.Position.Y:F0}, {p.Position.Z:F0})")) +
                                  (g.Count() > 3 ? "; …" : ""));
        }
        foreach (var n in facility.Notes)
            Console.WriteLine("Замечание: " + n);
        if (o.Get("out") is { } outFile)
        {
            File.WriteAllBytes(outFile, facility.Write());
            Console.WriteLine($"Файл уровня: {Path.GetFullPath(outFile)} (собран из данных игры — не для раздачи)");
        }
        return 0;
    }

    private static int Coop(Options o)
    {
        using var game = OpenGame(o);
        var launcher = o.Get("launcher") ?? CoopMod.FindLauncher();
        var status = CoopMod.Inspect(game.Install, launcher);
        Console.WriteLine($"Совместная игра: {CoopMod.Title}, автор {CoopMod.Author}");
        Console.WriteLine($"Страница мода: {CoopMod.ReleasesUrl}");
        foreach (var c in status.Checks)
        {
            var mark = c.Level switch { CoopLevel.Ok => "ок ", CoopLevel.Info => " i ", CoopLevel.Warning => " ! ", _ => "ОШ " };
            Console.WriteLine($"  [{mark}] {c.Title}: {c.Details}");
        }
        Console.WriteLine(status.Ready ? "Всё готово к совместной игре." : "К совместной игре пока не готово — см. строки выше.");
        if (o.Has("start"))
        {
            if (status.LauncherPath == null)
                return Fail("Лаунчер мода не найден: укажите --launcher <путь к Exanima Co-op.exe>");
            using var p = CoopMod.StartLauncher(status.LauncherPath);
            Console.WriteLine($"Лаунчер мода запущен (PID {p.Id})");
        }
        return status.State is CoopInstallState.Partial or CoopInstallState.OtherLoader || !status.GameSupported ? 2 : 0;
    }

    private sealed class Options
    {
        private readonly Dictionary<string, string?> _named = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Key, string Value)> _repeated = new();
        public List<string> Positional { get; } = new();
        public bool Verbose => Has("verbose");

        public static Options Parse(string[] args)
        {
            var o = new Options();
            string[] withValue = ["together", "game", "scale", "level", "project", "select", "dot", "scene", "launcher", "out", "name", "author", "version", "description", "requires", "plugins", "helper", "name-en",
                "detect", "keep", "hostility", "restraint", "seconds", "latency", "jitter", "loss", "clients", "address", "port", "at", "for",
                "length", "strength", "softness", "size", "steps", "opening", "material", "top", "turn", "mass", "model", "kind", "draw", "gravity", "resistance", "friction", "race", "hold", "motion", "action", "clip", "icon", "look", "only-fix", "as", "view",
                "hour", "clouds", "rain", "fog", "wind", "day", "who", "goods", "rank", "amount", "asks", "gives", "purse", "every", "always", "money", "grows", "begins", "pace"];
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--"))
                {
                    var key = args[i][2..];
                    string? value = null;
                    if (withValue.Contains(key, StringComparer.OrdinalIgnoreCase) && i + 1 < args.Length)
                        value = args[++i];
                    o._named[key] = value;
                    if (value != null)
                        o._repeated.Add((key, value));
                    // a typo must not silently give another result (a plain copy instead of the test level, say)
                    if (!withValue.Contains(key, StringComparer.OrdinalIgnoreCase) && !Flags.Contains(key, StringComparer.OrdinalIgnoreCase))
                        Console.Error.WriteLine($"Неизвестный параметр --{key}: он не учтён. Справка: eck help");
                }
                else
                {
                    o.Positional.Add(args[i]);
                }
            }
            return o;
        }

        /// <summary>Options without a value that the commands know.</summary>
        private static readonly string[] Flags =
        [
            "verbose", "round", "still", "solid", "ghost", "entry", "facility", "fixed-camera", "fullscreen", "no-creatures", "no-fixes", "no-lights", "no-opponent", "object",
            "quick", "raw", "roundtrip", "run", "sound", "start", "start-room", "plain", "no-views", "no-network", "no-saves", "island", "anew", "help", "opponent", "window", "delete-saves",
            "this-computer", "reset", "no-predict", "no-interp", "bot", "no-torch", "runtime", "bodies", "no-check", "all", "no-words", "no-body", "english", "go-on", "whole", "no-bars", "indoors", "remove", "sample", "told",
        ];

        public bool Has(string key) => _named.ContainsKey(key);
        public string? Get(string key) => _named.GetValueOrDefault(key);
        /// <summary>Every value of an option given several times (e.g. --requires a.eckmod --requires b.eckmod).</summary>
        public List<string> All(string key) =>
            _repeated.Where(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).ToList();

        public string Arg(int index, string what) =>
            Positional.ElementAtOrDefault(index) ?? throw new ArgumentException($"Не указан параметр «{what}». Справка: eck help");
    }
}
