// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_markdown_plus/flutter_markdown_plus.dart';
import 'package:url_launcher/url_launcher.dart';
import '../app_state.dart';
import '../models/app_models.dart';
import '../services/advisor.dart' show challengeReviewQuestion;
import '../widgets/companion_widgets.dart';
import 'guide_screen.dart';

class AssistantScreen extends StatefulWidget {
  const AssistantScreen({
    super.key,
    required this.state,
    required this.navigate,
  });
  final AppState state;
  final ValueChanged<int> navigate;

  @override
  State<AssistantScreen> createState() => _AssistantScreenState();
}

class _AssistantScreenState extends State<AssistantScreen> {
  final _input = TextEditingController();
  final _scroll = ScrollController();
  int _lastMessageCount = 0;

  @override
  void dispose() {
    _input.dispose();
    _scroll.dispose();
    super.dispose();
  }

  void _send([String? suggested]) {
    final text = suggested ?? _input.text;
    if (text.trim().isEmpty || widget.state.chatting || widget.state.busy) {
      return;
    }
    _input.clear();
    FocusScope.of(context).unfocus();
    widget.state.sendMessage(text);
  }

  @override
  Widget build(BuildContext context) {
    final state = widget.state;
    final configured =
        state.settings.baseUrl.isNotEmpty && state.settings.model.isNotEmpty;
    if (_lastMessageCount != state.messages.length) {
      _lastMessageCount = state.messages.length;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || !_scroll.hasClients) return;
        final duration = motionDuration(context);
        if (duration == Duration.zero) {
          _scroll.jumpTo(_scroll.position.maxScrollExtent);
        } else {
          _scroll.animateTo(
            _scroll.position.maxScrollExtent,
            duration: duration,
            curve: Curves.easeOutCubic,
          );
        }
      });
    }
    return Column(
      children: [
        Expanded(
          child: ListView(
            controller: _scroll,
            padding: const EdgeInsets.fromLTRB(20, 16, 20, 20),
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: Text(
                      '养成，有据可循',
                      style: Theme.of(context).textTheme.headlineMedium,
                    ),
                  ),
                  PressScale(
                    child: IconButton(
                      onPressed: () => widget.navigate(3),
                      tooltip: '配置模型服务',
                      icon: const Icon(Icons.tune_rounded, color: mutedInk),
                    ),
                  ),
                  if (state.messages.isNotEmpty)
                    PressScale(
                      child: IconButton(
                        onPressed: state.chatting ? null : state.clearChat,
                        tooltip: '新对话',
                        icon: const Icon(Icons.edit_square, color: mutedInk),
                      ),
                    ),
                ],
              ),
              const SizedBox(height: 5),
              const Text('根据养成和挑战记录，梳理下一步'),
              const SizedBox(height: 20),
              if (state.selectedGameId != 'punish') ...[
                SurfaceCard(
                  onTap: () => openWavesGuide(context, state),
                  padding: const EdgeInsets.all(16),
                  child: Row(
                    children: [
                      const Icon(Icons.menu_book_rounded, color: brandBlue),
                      const SizedBox(width: 14),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              '鸣潮攻略站',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 3),
                            Text(
                              '配队与养成 · 无需配置模型',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                        ),
                      ),
                      const Icon(Icons.chevron_right_rounded, color: mutedInk),
                    ],
                  ),
                ),
                const SizedBox(height: 12),
              ],
              SurfaceCard(
                padding: const EdgeInsets.all(15),
                color: const Color(0xFFEAF0FF),
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Icon(
                      state.settings.shareAccountData
                          ? Icons.manage_accounts_outlined
                          : Icons.lock_outline_rounded,
                      color: brandBlue,
                      size: 21,
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            _contextTitle(state),
                            style: const TextStyle(
                              fontSize: 13,
                              fontWeight: FontWeight.w600,
                              color: brandBlue,
                            ),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            state.settings.shareAccountData
                                ? '仅分享角色养成与挑战记录，不发送账号信息，不联网搜索'
                                : state.settings.searchApiKey.isEmpty
                                ? '未配置搜索服务 · 对话仅使用已有资料'
                                : '已配置联网搜索 · 回答可附攻略来源',
                            style: const TextStyle(
                              fontSize: 11,
                              color: Color(0xFF596F9E),
                            ),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 20),
              if (!configured) ...[
                EmptyPanel(
                  icon: Icons.auto_awesome_outlined,
                  title: '接入你常用的模型',
                  description: '填写兼容接口和模型名称。\n按需开启数据读取，即可获得个性化建议。',
                  action: ActionButton(
                    label: '配置模型',
                    icon: Icons.tune_rounded,
                    onPressed: () => widget.navigate(3),
                  ),
                ),
                const SizedBox(height: 20),
              ],
              if (state.messages.isEmpty) ...[
                const SectionHeading(title: '从一个问题开始'),
                for (final prompt in [
                  (
                    '养成优先级',
                    '根据我当前的角色和装备，分析接下来最值得投入的养成方向。',
                    Icons.trending_up_rounded,
                  ),
                  (
                    '检查角色短板',
                    '检查角色的武器、技能与装备，列出有数据支持的提升点。',
                    Icons.fact_check_outlined,
                  ),
                  if (state.settings.shareAccountData)
                    ('挑战复盘', challengeReviewQuestion, Icons.flag_outlined)
                  else
                    (
                      '查找最新攻略',
                      '先确认我当前的游戏，再联网核查当前版本的养成攻略，给出来源与适用范围。',
                      Icons.travel_explore_rounded,
                    ),
                ])
                  Padding(
                    padding: const EdgeInsets.only(bottom: 10),
                    child: SurfaceCard(
                      onTap: configured && !state.chatting
                          ? () => _input.text = prompt.$2
                          : null,
                      padding: const EdgeInsets.all(17),
                      child: Row(
                        children: [
                          Icon(prompt.$3, color: brandBlue, size: 22),
                          const SizedBox(width: 13),
                          Expanded(
                            child: Text(
                              prompt.$1,
                              style: const TextStyle(
                                fontSize: 14,
                                fontWeight: FontWeight.w500,
                                color: ink,
                              ),
                            ),
                          ),
                          const Icon(
                            Icons.arrow_outward_rounded,
                            color: mutedInk,
                            size: 17,
                          ),
                        ],
                      ),
                    ),
                  ),
              ],
              for (final message in state.messages)
                Padding(
                  padding: const EdgeInsets.only(bottom: 18),
                  child: MotionEntry(child: _MessageBubble(message: message)),
                ),
              if (state.chatting)
                Semantics(
                  liveRegion: true,
                  child: SurfaceCard(
                    padding: const EdgeInsets.all(18),
                    child: Row(
                      children: [
                        const SizedBox(
                          width: 17,
                          height: 17,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Text(
                            state.chatStatus ?? '正在整理建议',
                            style: const TextStyle(
                              fontSize: 13,
                              color: mutedInk,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
          child: Material(
            color: Colors.white,
            borderRadius: BorderRadius.circular(24),
            child: Padding(
              padding: const EdgeInsets.fromLTRB(8, 6, 8, 6),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  Expanded(
                    child: TextField(
                      controller: _input,
                      enabled: configured && !state.chatting,
                      style: const TextStyle(fontSize: 16, color: ink),
                      minLines: 1,
                      maxLines: 4,
                      textInputAction: TextInputAction.newline,
                      decoration: const InputDecoration(
                        filled: false,
                        hintText: '说说你的养成目标',
                        contentPadding: EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 12,
                        ),
                        border: InputBorder.none,
                        enabledBorder: InputBorder.none,
                        focusedBorder: InputBorder.none,
                      ),
                    ),
                  ),
                  Padding(
                    padding: const EdgeInsets.only(bottom: 1),
                    child: PressScale(
                      child: IconButton.filled(
                        onPressed: configured && !state.chatting && !state.busy
                            ? () => _send()
                            : null,
                        tooltip: '发送消息',
                        icon: const Icon(Icons.arrow_upward_rounded),
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ],
    );
  }

  String _contextTitle(AppState state) {
    if (!state.settings.shareAccountData) return '通用咨询 · 尚未授权读取个人数据';
    if (state.needsAccount) return '请先在概览或角色页选择账号';
    final account = state.selectedAccount;
    if (account == null) return '已授权数据读取 · 等待同步账号';
    return '${state.selectedGame!['name']} · 个性化分析';
  }
}

class _MessageBubble extends StatelessWidget {
  const _MessageBubble({required this.message});
  final ChatMessage message;

  @override
  Widget build(BuildContext context) {
    final user = message.role == 'user';
    return SurfaceCard(
      color: user ? const Color(0xFFEAF0FF) : Colors.white,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Icon(
                user
                    ? Icons.person_outline_rounded
                    : Icons.auto_awesome_outlined,
                color: brandBlue,
                size: 17,
              ),
              const SizedBox(width: 7),
              Text(
                user ? '你' : '养成助手',
                style: const TextStyle(
                  fontSize: 12,
                  fontWeight: FontWeight.w600,
                  color: brandBlue,
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          if (user)
            SelectableText(
              message.content,
              style: const TextStyle(fontSize: 14, height: 1.65, color: ink),
            )
          else
            MarkdownBody(
              data: message.content,
              selectable: true,
              imageBuilder: (_, _, _) => const Text('图片引用请打开原文查看'),
              styleSheet: MarkdownStyleSheet.fromTheme(Theme.of(context))
                  .copyWith(
                    p: const TextStyle(fontSize: 14, height: 1.75, color: ink),
                    h1: const TextStyle(
                      fontSize: 21,
                      height: 1.6,
                      fontWeight: FontWeight.w700,
                      color: ink,
                    ),
                    h2: const TextStyle(
                      fontSize: 18,
                      height: 1.6,
                      fontWeight: FontWeight.w700,
                      color: ink,
                    ),
                    h3: const TextStyle(
                      fontSize: 16,
                      height: 1.6,
                      fontWeight: FontWeight.w700,
                      color: ink,
                    ),
                    a: const TextStyle(
                      color: brandBlue,
                      decoration: TextDecoration.underline,
                    ),
                    blockquoteDecoration: BoxDecoration(
                      color: const Color(0xFFF4F6FA),
                      borderRadius: BorderRadius.circular(12),
                    ),
                    tableBody: const TextStyle(fontSize: 12, color: ink),
                  ),
              onTapLink: (text, href, title) => _openSource(context, href),
            ),
        ],
      ),
    );
  }

  Future<void> _openSource(BuildContext context, String? href) async {
    final uri = href == null ? null : Uri.tryParse(href);
    if (uri == null ||
        !['http', 'https'].contains(uri.scheme) ||
        uri.host.isEmpty) {
      return;
    }
    try {
      final opened = await launchUrl(uri, mode: LaunchMode.externalApplication);
      if (!opened && context.mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('无法打开来源链接')));
      }
    } on Exception {
      if (context.mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(const SnackBar(content: Text('无法打开来源链接')));
      }
    }
  }
}
