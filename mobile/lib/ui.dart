import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:url_launcher/url_launcher.dart';

import 'api.dart';
import 'theme.dart';

String money(Object? v) => '${NumberFormat.decimalPattern('vi').format((v as num?) ?? 0)} đ';

String shortMoney(Object? v) {
  final n = (v as num?) ?? 0;
  final f = NumberFormat('#,##0.#', 'vi');
  if (n.abs() >= 1e9) return '${f.format(n / 1e9)} tỷ';
  if (n.abs() >= 1e6) return '${f.format(n / 1e6)} tr';
  return NumberFormat.decimalPattern('vi').format(n);
}

String date(Object? v, {bool time = false}) {
  final d = DateTime.tryParse(v as String? ?? '');
  return d == null ? '' : DateFormat(time ? 'HH:mm dd/MM/yyyy' : 'dd/MM/yyyy').format(d);
}

const stages = {
  'Prospecting': 'Tìm hiểu nhu cầu',
  'Qualification': 'Đánh giá',
  'Proposal': 'Gửi đề xuất / báo giá',
  'Negotiation': 'Đàm phán',
  'ClosedWon': 'Thắng',
  'ClosedLost': 'Thua',
};
const leadStatuses = {'New': 'Mới', 'Contacted': 'Đã liên hệ', 'Qualified': 'Đủ điều kiện', 'Unqualified': 'Không phù hợp', 'Converted': 'Đã chuyển đổi'};
const activityTypes = {'Call': 'Cuộc gọi', 'Meeting': 'Cuộc họp', 'Email': 'Email', 'Task': 'Công việc'};
const activityIcons = {'Call': Icons.call, 'Meeting': Icons.groups, 'Email': Icons.mail, 'Task': Icons.task_alt};

void toast(BuildContext context, String message) =>
    ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(message)));

/// Chạy một thao tác ghi dữ liệu, báo lỗi nếu có; trả về true khi thành công.
Future<bool> run(BuildContext context, Future<void> Function() action, [String? done]) async {
  try {
    await action();
    if (context.mounted && done != null) toast(context, done);
    return true;
  } on ApiException catch (e) {
    if (context.mounted) toast(context, e.message);
    return false;
  }
}

Future<void> openLink(BuildContext context, String scheme, String value) async {
  if (!await launchUrl(Uri(scheme: scheme, path: value)) && context.mounted) toast(context, 'Máy không mở được: $value');
}

/// Hỏi người dùng một đoạn văn bản; trả về null khi huỷ.
Future<String?> askText(BuildContext context, String title, {bool required = false}) {
  final controller = TextEditingController();
  return showDialog<String>(
    context: context,
    builder: (c) => AlertDialog(
      title: Text(title),
      content: TextField(controller: controller, autofocus: true, minLines: 2, maxLines: 5),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c), child: const Text('Huỷ')),
        FilledButton(
          onPressed: () {
            if (required && controller.text.trim().isEmpty) return;
            Navigator.pop(c, controller.text.trim());
          },
          child: const Text('Đồng ý'),
        ),
      ],
    ),
  );
}

/// Tải dữ liệu, hiện vòng chờ / lỗi và cho kéo xuống để tải lại.
class Loader<T> extends StatefulWidget {
  const Loader({super.key, required this.load, required this.builder});
  final Future<T> Function() load;
  final List<Widget> Function(BuildContext context, T data, VoidCallback reload) builder;

  @override
  State<Loader<T>> createState() => _LoaderState<T>();
}

class _LoaderState<T> extends State<Loader<T>> {
  late Future<T> future = widget.load();

  Future<void> reload() async {
    final next = widget.load();
    setState(() {
      future = next;
    });
    try {
      await next;
    } catch (_) {
      // FutureBuilder hiển thị lỗi
    }
  }

  @override
  Widget build(BuildContext context) => FutureBuilder<T>(
        future: future,
        builder: (context, snapshot) {
          if (snapshot.connectionState != ConnectionState.done) return const Center(child: CircularProgressIndicator());
          return RefreshIndicator(
            onRefresh: reload,
            child: ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.only(bottom: 88),
              children: snapshot.hasError
                  ? [Empty('${snapshot.error}', icon: Icons.cloud_off), Center(child: TextButton(onPressed: reload, child: const Text('Thử lại')))]
                  : widget.builder(context, snapshot.data as T, reload),
            ),
          );
        },
      );
}

class Empty extends StatelessWidget {
  const Empty(this.text, {super.key, this.icon = Icons.inbox_outlined});
  final String text;
  final IconData icon;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.all(40),
        child: Column(children: [
          IconBadge(icon, muted, size: 72),
          const SizedBox(height: 12),
          Text(text, textAlign: TextAlign.center, style: const TextStyle(color: muted)),
        ]),
      );
}

class Section extends StatelessWidget {
  const Section(this.title, {super.key});
  final String title;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(18, 18, 16, 2),
        child: Text(title, style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w700, color: ink)),
      );
}

enum ContactKind { phone, email, idCard }

/// Số điện thoại / email / CCCD: bấm để gọi, gửi. Giá trị đang bị che thì bấm "Hiện" (có ghi nhật ký).
class ContactLine extends StatefulWidget {
  const ContactLine({super.key, required this.value, required this.type, required this.id, required this.kind});
  final String? value;
  final String type;
  final int id;
  final ContactKind kind;

  @override
  State<ContactLine> createState() => _ContactLineState();
}

class _ContactLineState extends State<ContactLine> {
  String? revealed;

  static const _icons = {ContactKind.phone: Icons.call, ContactKind.email: Icons.mail, ContactKind.idCard: Icons.badge_outlined};
  // Khoá trong kết quả /mobile/v1/reveal (đặt tên khác "phone"/"email"/"idNumber" để bộ lọc che không che lại)
  static const _revealKeys = {ContactKind.phone: 'number', ContactKind.email: 'mail', ContactKind.idCard: 'card'};

  @override
  Widget build(BuildContext context) {
    final value = revealed ?? widget.value;
    if (value == null || value.isEmpty) return const SizedBox.shrink();
    final masked = value.contains('•');
    return ListTile(
      leading: Icon(_icons[widget.kind]),
      title: Text(widget.kind == ContactKind.idCard ? 'CCCD: $value' : value),
      trailing: masked
          ? TextButton(
              onPressed: () => run(context, () async {
                final r = await api.get('mobile/v1/reveal', {'type': widget.type, 'id': '${widget.id}'});
                setState(() => revealed = r[_revealKeys[widget.kind]] as String?);
              }),
              child: const Text('Hiện'),
            )
          : null,
      onTap: masked || widget.kind == ContactKind.idCard ? null : () => openLink(context, widget.kind == ContactKind.phone ? 'tel' : 'mailto', value),
    );
  }
}

const genders = {'Male': 'Nam', 'Female': 'Nữ', 'Other': 'Khác'};

/// "Nữ · 34 tuổi · SN 12/05" cho khách hàng cá nhân
String personLine(Map<String, dynamic> c) {
  final birth = DateTime.tryParse(c['birthDate'] as String? ?? '');
  final now = DateTime.now();
  int? age;
  if (birth != null) {
    age = now.year - birth.year;
    if (DateTime(now.year, birth.month, birth.day).isAfter(DateTime(now.year, now.month, now.day))) age--;
  }
  return [
    genders[c['gender']],
    if (age != null) '$age tuổi',
    if (birth != null) 'SN ${DateFormat('dd/MM').format(birth)}',
  ].whereType<String>().join(' · ');
}
