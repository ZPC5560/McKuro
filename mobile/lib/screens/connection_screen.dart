// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import '../app_state.dart';
import '../models/app_models.dart';
import '../widgets/companion_widgets.dart';
import '../widgets/selection_sheet.dart';
import 'kuro_login_screen.dart';

class ConnectionScreen extends StatefulWidget {
  const ConnectionScreen({super.key, required this.state});
  final AppState state;

  @override
  State<ConnectionScreen> createState() => _ConnectionScreenState();
}

class _ConnectionScreenState extends State<ConnectionScreen> {
  final _pairForm = GlobalKey<FormState>();
  final _settingsForm = GlobalKey<FormState>();
  final _host = TextEditingController();
  final _port = TextEditingController(text: '24680');
  final _code = TextEditingController();
  final _codeFocus = FocusNode();
  late final TextEditingController _baseUrl;
  late final TextEditingController _apiKey;
  late final TextEditingController _model;
  late final TextEditingController _searchApiKey;
  late String _searchProvider;
  late bool _shareAccountData;
  bool _showModelKey = false;
  bool _showSearchKey = false;

  @override
  void initState() {
    super.initState();
    final settings = widget.state.settings;
    _baseUrl = TextEditingController(text: settings.baseUrl);
    _apiKey = TextEditingController(text: settings.apiKey);
    _model = TextEditingController(text: settings.model);
    _searchApiKey = TextEditingController(text: settings.searchApiKey);
    _searchProvider = settings.searchProvider;
    _shareAccountData = settings.shareAccountData;
    final host = widget.state.connectionHost;
    if (host != null) _host.text = host;
    _port.text = widget.state.connectionPort.toString();
  }

  @override
  void dispose() {
    for (final controller in [
      _host,
      _port,
      _code,
      _baseUrl,
      _apiKey,
      _model,
      _searchApiKey,
    ]) {
      controller.dispose();
    }
    _codeFocus.dispose();
    super.dispose();
  }

  Future<void> _chooseSearchProvider() async {
    final next = await showAppSelectionSheet<String>(
      context,
      title: '搜索服务',
      subtitle: '为助手补充攻略来源与版本信息',
      selected: _searchProvider,
      keyPrefix: 'search-provider',
      footer: '密钥只保存在本机安全存储，不会同步到桌面。',
      options: const [
        SelectionOption<String>(
          value: 'brave',
          title: 'Brave Search',
          subtitle: '通用网页搜索与攻略检索',
          icon: Icons.travel_explore_rounded,
        ),
        SelectionOption<String>(
          value: 'tavily',
          title: 'Tavily',
          subtitle: '面向助手的网页检索与信息提取',
          icon: Icons.manage_search_rounded,
        ),
      ],
    );
    if (!mounted || next == null || next == _searchProvider) return;
    setState(() => _searchProvider = next);
  }

  @override
  Widget build(BuildContext context) {
    final state = widget.state;
    return ListView(
      padding: const EdgeInsets.fromLTRB(20, 16, 20, 28),
      children: [
        Text('连接你的\n养成工作台', style: Theme.of(context).textTheme.headlineLarge),
        const SizedBox(height: 10),
        const Text('桌面管数据，手机随时看'),
        const SizedBox(height: 24),
        SurfaceCard(
          onTap: () => Navigator.of(context).push(
            MaterialPageRoute<void>(builder: (_) => const KuroLoginScreen()),
          ),
          child: const Row(
            children: [
              Icon(Icons.qr_code_scanner_rounded, color: brandBlue, size: 26),
              SizedBox(width: 14),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '授权电脑登录',
                      style: TextStyle(fontWeight: FontWeight.w700),
                    ),
                    SizedBox(height: 4),
                    Text(
                      '登录库街区后扫码确认，无需配对',
                      style: TextStyle(fontSize: 13, color: mutedInk),
                    ),
                  ],
                ),
              ),
              Icon(Icons.chevron_right_rounded, color: mutedInk),
            ],
          ),
        ),
        const SizedBox(height: 16),
        if (state.isPaired) ...[
          SurfaceCard(
            color: const Color(0xFFEAF0FF),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(
                      Icons.desktop_windows_rounded,
                      color: brandBlue,
                      size: 26,
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Text(
                        state.desktopName!,
                        style: const TextStyle(
                          fontSize: 17,
                          fontWeight: FontWeight.w700,
                          color: ink,
                        ),
                      ),
                    ),
                    const StatusPill(label: '已配对', active: true),
                  ],
                ),
                const SizedBox(height: 12),
                Text(
                  '${state.connectionHost}:${state.connectionPort}',
                  style: const TextStyle(fontSize: 13, color: mutedInk),
                ),
                const SizedBox(height: 6),
                Text(
                  state.syncedAt == null
                      ? '尚未同步'
                      : '同步于 ${displayTime(state.syncedAt)}',
                  style: const TextStyle(fontSize: 12, color: mutedInk),
                ),
                const SizedBox(height: 16),
                Wrap(
                  spacing: 10,
                  runSpacing: 8,
                  children: [
                    ActionButton(
                      label: '立即同步',
                      icon: Icons.refresh_rounded,
                      onPressed: state.busy || state.chatting ? null : state.sync,
                    ),
                    PressScale(
                      child: TextButton(
                        onPressed: state.busy || state.chatting ? null : state.disconnect,
                        child: const Text('解除配对'),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(height: 20),
        ],
        SectionHeading(
          title: '附近的桌面',
          caption: '电脑和手机连接同一局域网',
          action: PressScale(
            child: IconButton(
              onPressed: state.busy || state.chatting ? null : state.discover,
              tooltip: '发现局域网设备',
              icon: const Icon(Icons.radar_rounded),
            ),
          ),
        ),
        if (state.devices.isEmpty)
          SurfaceCard(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  '在桌面设置中开启手机同步',
                  style: TextStyle(
                    fontSize: 15,
                    fontWeight: FontWeight.w600,
                    color: ink,
                  ),
                ),
                const SizedBox(height: 7),
                const Text(
                  '开启后点击发现设备，再输入桌面显示的配对码。',
                  style: TextStyle(fontSize: 13, color: mutedInk),
                ),
                const SizedBox(height: 16),
                ActionButton(
                  label: '发现设备',
                  icon: Icons.radar_rounded,
                  tonal: true,
                  onPressed: state.busy || state.chatting ? null : state.discover,
                ),
              ],
            ),
          )
        else ...[
          for (final device in state.devices)
            Padding(
              padding: const EdgeInsets.only(bottom: 10),
              child: SurfaceCard(
                onTap: () {
                  _host.text = device.host;
                  _port.text = device.port.toString();
                  _codeFocus.requestFocus();
                },
                child: Row(
                  children: [
                    const Icon(
                      Icons.computer_rounded,
                      color: brandBlue,
                      size: 28,
                    ),
                    const SizedBox(width: 15),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            device.deviceName,
                            style: const TextStyle(
                              fontSize: 15,
                              fontWeight: FontWeight.w600,
                              color: ink,
                            ),
                          ),
                          const SizedBox(height: 5),
                          Text(
                            '${device.host}:${device.port}',
                            style: const TextStyle(fontSize: 12),
                          ),
                        ],
                      ),
                    ),
                    const Icon(Icons.chevron_right_rounded, color: mutedInk),
                  ],
                ),
              ),
            ),
        ],
        const SizedBox(height: 20),
        const SectionHeading(title: '配对桌面', caption: '发现不到时，可手动输入桌面地址'),
        SurfaceCard(
          child: Form(
            key: _pairForm,
            child: Column(
              children: [
                TextFormField(
                  controller: _host,
                  style: const TextStyle(fontSize: 16),
                  autocorrect: false,
                  keyboardType: TextInputType.url,
                  textInputAction: TextInputAction.next,
                  decoration: const InputDecoration(
                    labelText: '桌面 IP 地址',
                    hintText: '192.168.1.100',
                    prefixIcon: Icon(Icons.lan_outlined),
                  ),
                  validator: (value) =>
                      value == null || value.trim().isEmpty ? '请输入桌面地址' : null,
                ),
                const SizedBox(height: 14),
                Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Expanded(
                      flex: 2,
                      child: TextFormField(
                        controller: _port,
                        style: const TextStyle(fontSize: 16),
                        keyboardType: TextInputType.number,
                        inputFormatters: [
                          FilteringTextInputFormatter.digitsOnly,
                        ],
                        decoration: const InputDecoration(labelText: '端口'),
                        validator: (value) {
                          final port = int.tryParse(value ?? '');
                          return port == null || port < 1 || port > 65535
                              ? '端口无效'
                              : null;
                        },
                      ),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      flex: 3,
                      child: TextFormField(
                        controller: _code,
                        focusNode: _codeFocus,
                        style: const TextStyle(fontSize: 18, letterSpacing: 3),
                        keyboardType: TextInputType.number,
                        maxLength: 6,
                        inputFormatters: [
                          FilteringTextInputFormatter.digitsOnly,
                        ],
                        decoration: const InputDecoration(
                          labelText: '六位配对码',
                          counterText: '',
                        ),
                        validator: (value) =>
                            value?.length == 6 ? null : '请输入六位配对码',
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 18),
                SizedBox(
                  width: double.infinity,
                  child: ActionButton(
                    label: '配对并同步',
                    icon: Icons.link_rounded,
                    onPressed: state.busy || state.chatting
                        ? null
                        : () {
                            if (!_pairForm.currentState!.validate()) return;
                            FocusScope.of(context).unfocus();
                            state.pair(
                              host: _host.text.trim(),
                              port: int.parse(_port.text),
                              code: _code.text,
                            );
                          },
                  ),
                ),
                const SizedBox(height: 12),
                const Text(
                  '仅在可信局域网使用。手机不需要库街区账号或密码。',
                  style: TextStyle(fontSize: 11, color: mutedInk),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 28),
        const SectionHeading(title: '模型服务', caption: '接入支持工具调用的 OpenAI 兼容接口'),
        SurfaceCard(
          child: Form(
            key: _settingsForm,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                TextFormField(
                  controller: _baseUrl,
                  style: const TextStyle(fontSize: 16),
                  keyboardType: TextInputType.url,
                  autocorrect: false,
                  textInputAction: TextInputAction.next,
                  decoration: const InputDecoration(
                    labelText: 'API 地址',
                    hintText: 'https://api.example.com/v1',
                  ),
                  validator: (value) {
                    if (value == null || value.trim().isEmpty) return null;
                    final uri = Uri.tryParse(value.trim());
                    return uri == null ||
                            !['https', 'http'].contains(uri.scheme) ||
                            uri.host.isEmpty
                        ? '请输入完整的 API 地址'
                        : null;
                  },
                ),
                const SizedBox(height: 14),
                TextFormField(
                  controller: _apiKey,
                  style: const TextStyle(fontSize: 16),
                  obscureText: !_showModelKey,
                  autocorrect: false,
                  enableSuggestions: false,
                  decoration: InputDecoration(
                    labelText: 'API Key',
                    suffixIcon: PressScale(
                      child: IconButton(
                        onPressed: () =>
                            setState(() => _showModelKey = !_showModelKey),
                        tooltip: _showModelKey ? '隐藏模型密钥' : '显示模型密钥',
                        icon: Icon(
                          _showModelKey
                              ? Icons.visibility_off_outlined
                              : Icons.visibility_outlined,
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 14),
                TextFormField(
                  controller: _model,
                  style: const TextStyle(fontSize: 16),
                  autocorrect: false,
                  decoration: const InputDecoration(
                    labelText: '模型名称',
                    hintText: '服务商提供的模型 ID',
                  ),
                ),
                const SizedBox(height: 18),
                const Divider(),
                const SizedBox(height: 14),
                const Text(
                  '联网搜索',
                  style: TextStyle(
                    fontSize: 15,
                    fontWeight: FontWeight.w700,
                    color: ink,
                  ),
                ),
                const SizedBox(height: 6),
                const Text(
                  '为模型补充攻略来源、版本信息和当前数据。',
                  style: TextStyle(fontSize: 12, color: mutedInk),
                ),
                const SizedBox(height: 16),
                Text(
                  '搜索服务',
                  style: const TextStyle(
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                    color: mutedInk,
                  ),
                ),
                const SizedBox(height: 6),
                _SearchProviderCard(
                  provider: _searchProvider,
                  enabled: true,
                  onTap: _chooseSearchProvider,
                ),
                const SizedBox(height: 14),
                TextFormField(
                  controller: _searchApiKey,
                  style: const TextStyle(fontSize: 16),
                  obscureText: !_showSearchKey,
                  autocorrect: false,
                  enableSuggestions: false,
                  decoration: InputDecoration(
                    labelText: '搜索 API Key',
                    suffixIcon: PressScale(
                      child: IconButton(
                        onPressed: () =>
                            setState(() => _showSearchKey = !_showSearchKey),
                        tooltip: _showSearchKey ? '隐藏搜索密钥' : '显示搜索密钥',
                        icon: Icon(
                          _showSearchKey
                              ? Icons.visibility_off_outlined
                              : Icons.visibility_outlined,
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(height: 14),
                const Divider(),
                SwitchListTile.adaptive(
                  contentPadding: EdgeInsets.zero,
                  title: const Text(
                    '仅分享角色养成和挑战数据',
                    style: TextStyle(
                      fontSize: 14,
                      fontWeight: FontWeight.w600,
                      color: ink,
                    ),
                  ),
                  subtitle: const Text(
                    '模型会收到你的提问和最近对话。开启后可读取所选角色档案和挑战记录，不提供身份、每日、抽卡或游玩数据，并暂停联网搜索。',
                    style: TextStyle(fontSize: 12, color: mutedInk),
                  ),
                  value: _shareAccountData,
                  onChanged: (value) =>
                      setState(() => _shareAccountData = value),
                ),
                const SizedBox(height: 10),
                ActionButton(
                  label: '保存服务配置',
                  icon: Icons.check_rounded,
                  onPressed: state.busy || state.chatting
                      ? null
                      : () async {
                          if (!_settingsForm.currentState!.validate()) return;
                          FocusScope.of(context).unfocus();
                          await state.saveSettings(
                            AppSettings(
                              baseUrl: _baseUrl.text.trim(),
                              apiKey: _apiKey.text.trim(),
                              model: _model.text.trim(),
                              searchProvider: _searchProvider,
                              searchApiKey: _searchApiKey.text.trim(),
                              shareAccountData: _shareAccountData,
                            ),
                          );
                          if (!context.mounted || state.error != null) return;
                          ScaffoldMessenger.of(context).showSnackBar(
                            const SnackBar(content: Text('服务配置已保存')),
                          );
                        },
                ),
                const SizedBox(height: 12),
                const Text(
                  '密钥保存在本机安全存储中，不会同步到桌面。',
                  style: TextStyle(fontSize: 11, color: mutedInk),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

class _SearchProviderCard extends StatelessWidget {
  const _SearchProviderCard({
    required this.provider,
    required this.enabled,
    required this.onTap,
  });
  final String provider;
  final bool enabled;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final tavily = provider == 'tavily';
    return Material(
      color: const Color(0xFFF4F6FA),
      borderRadius: BorderRadius.circular(16),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        key: const ValueKey('search-provider-picker'),
        onTap: enabled ? onTap : null,
        splashColor: brandBlue.withValues(alpha: .07),
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 13),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(16),
            border: Border.all(color: const Color(0xFFE3E9F3)),
          ),
          child: Row(
            children: [
              const Icon(Icons.travel_explore_rounded, size: 20, color: brandBlue),
              const SizedBox(width: 11),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      tavily ? 'Tavily' : 'Brave Search',
                      style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700, color: ink),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      tavily ? '面向助手的网页检索与信息提取' : '通用网页搜索与攻略检索',
                      style: const TextStyle(fontSize: 11.5, color: mutedInk),
                    ),
                  ],
                ),
              ),
              const SizedBox(width: 8),
              const Icon(Icons.keyboard_arrow_down_rounded, color: mutedInk, size: 22),
            ],
          ),
        ),
      ),
    );
  }
}
