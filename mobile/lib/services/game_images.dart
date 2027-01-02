// Only public game resources. No signed queries, embedded credentials,
// arbitrary URLs from articles, or account fields are used to construct links.
final _guideImage = RegExp(
  r'^https://guide-res\.aki-game\.com/(?:introduction/material/[a-zA-Z0-9_-]{1,96}|gm/image/weapon)/[a-zA-Z0-9_-]{1,128}\.(?:png|webp|jpe?g)$',
);
final _profileImage = RegExp(
  r'^https://web-static\.kurobbs\.com/adminConfig/\d+/(role_icon|role_pic|weapon_icon|role_skill_icon|phantom_icon|element_group_pic|role_attribute_icon|chain_icon|phantom_attribute_icon_two)/\d+\.(?:png|webp|jpe?g)$',
);

String? guideImage(Object? value) =>
    value is String && _guideImage.hasMatch(value) ? value : null;

String? profileImage(Object? value, String folder) =>
    value is String && _profileImage.firstMatch(value)?.group(1) == folder
    ? value
    : null;
