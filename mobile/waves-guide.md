# 鸣潮养成助手参考资料

随行端在普通鸣潮对话前把游戏规则、各版本的代表角色和有时限的玩法增益写入模型的系统消息，再处理问题和工具请求。资料在 2027 年 1 月 1 日核对，存放在 [waves_guide.dart](lib/services/waves_guide.dart)。适用国服，以 UTC+8 计算日期。非鸣潮问题不加载这份资料。

「鸣潮攻略站」页使用[官方攻略站](https://mcguide.kurogames.com/)的公开目录与玩家攻略。配队依据来自各共鸣模态的队友位置和可替补角色，战斗风格标签参考[共鸣者图鉴](https://wiki.biligame.com/wutheringwaves/共鸣者)。标签匹配表示可能受益，实际生效需要满足角色技能与换人条件。此页的 AI 分析使用通用战斗规则和当前队伍，不引入历史卡池或无关配队示例。

## 如何理解建议

- 角色标签分为属性、主要伤害、能给队友提供的增益和触发条件。以丽贝卡为例，个人侧重导电普攻，可给队友提供重击加深。评估她自己的声骸时，要分清两种受益方向。见[鸣潮 3.4 版本说明](https://www.taptap.cn/moment/812806954857530196)。
- 区分协奏换人的变奏和延奏、共鸣解放所需的能量，以及技能描述里的伤害判定。队伍建议会考虑增益持续时间、切人限制、敌人抗性与生存需求。可参考[鸣潮档案馆入门说明](https://wutheringwaves.gamearchive.fyi/zh-hans/guide)、[异常效应伤害](https://wiki.biligame.com/wutheringwaves/名词注释/异常效应伤害)和[卡提希娅配队](https://www.gamersky.com/handbook/202512/2068740.shtml)。
- 版本主推按首发代表角色整理。复刻、当期环境和个人养成收益分别判断。没有读取到角色或装备详情时，先补齐资料再判断。

配队按已知技能机制和实际养成判断，补充参照库街区图鉴的[折枝](https://wiki.kurobbs.com/mc/item/1269802618305703936)、[丽贝卡](https://wiki.kurobbs.com/mc/item/1502681773647212544)与[忌炎攻略](https://www.taptap.cn/moment/541616439455384681)。

[协奏能量说明](https://wiki.biligame.com/wutheringwaves/名词注释/协奏能量)和[武器图鉴](https://wiki.kurobbs.com/mc/item/1421945933416558592)可用于区分换人技能、解放充能与武器强化。声骸单件的合鸣标签只证明所属套装，实战加成另看件数和触发条件。

用[声骸主词条范围](https://www.gamersky.com/handbook/202405/1750768.shtml)和[库街区配装示例](https://wiki.kurobbs.com/mc/item/1339686820971888640)核对费用。4 费可选暴击率或暴击伤害，3 费可选属性伤害加成，二者不能在同一费用内互换。轮换测试要区分普通换人和满协奏换人。以[丽贝卡的延奏技能「好搭档」](https://nod.wiki/zh-cn/wuthering-waves/wiki/characters/1308?section=skills)为例，重击加深给下一位登场者，再次切人会提前结束。

## 版本资料

| 范围 | 资料来源 |
|---|---|
| 早期角色及历史卡池 | [1.0 至 1.3](https://wiki.bittopup.com/zh-CN/wuthering/banner?page=3) · [1.4 至 2.8](https://wiki.bittopup.com/zh-CN/wuthering/banner?page=2) |
| 3.0 至 3.3 | [3.0](https://www.taptap.cn/moment/752979031825058423) · [3.1](https://www.taptap.cn/moment/768413388739972380) · [3.2](https://www.taptap.cn/moment/783639393251361596) · [3.3](https://www.taptap.cn/moment/798617402794315766) |
| 3.4 至 3.8 | [3.4](https://www.taptap.cn/moment/812806954857530196) · [3.5](https://www.taptap.cn/moment/824412290345338817) · [3.6](https://www.taptap.cn/moment/839214754839921356) · [3.7](https://www.taptap.cn/moment/854139064348051537) · [3.8](https://www.taptap.cn/moment/869645690047825113) |
| 4.0 | [官网公告](https://mc.kurogames.com/main/news/detail/6045) · [版本内容](https://www.taptap.cn/moment/884388036517824123) · [第一阶段活动公告](https://www.taptap.cn/moment/884045222860816879?group_id=330015) · [第二阶段预告汇总](https://cfcshop.com/zh-CN/blog/wuthering-waves-version-40-pull-count-guide-how-many-astrites-and-pulls-can-f2p-players-save) |

## 限时玩法增益

卡池、深塔和海墟各自换期。资料采用社区攻略交叉核对，实际数值与生效范围以游戏内说明为准。没有收录的周期不套用旧增益。

| 玩法 | 收录期次及参考链接 |
|---|---|
| 逆境深塔深境区 | [2026 年 10 月 12 日](https://www.enjoygm.com/zh-TW/blog/wuthering-waves/wuwa-v3-7-tower-of-adversity-guide) · [11 月 9 日](https://www.enjoygm.com/zh-TW/blog/wuthering-waves/wuwa-v3-7-tower-of-adversity-nov-9-guide) · [12 月 7 日](https://www.enjoygm.com/zh-TW/blog/wuthering-waves/wuwa-v3-8-tower-of-adversity-dec-7-guide) · [分塔对照](https://kaption.one/endgame/wuthering-waves/tower-of-adversity/) |
| 冥歌海墟 | [2026 年 12 月 21 日至 2027 年 1 月 18 日](https://www.enjoygm.com/zh-TW/blog/wuthering-waves/wuwa-v4-0-whimpering-wastes-dec-21-guide) |

这些链接供查阅。个性化分析不会请求这些网站，也不会向搜索服务发送角色列表、装备或战绩。
