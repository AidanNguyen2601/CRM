import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

String qty(Object? v) {
  final n = (v as num?) ?? 0;
  return n == n.roundToDouble() ? n.toInt().toString() : n.toStringAsFixed(2);
}

/// Tra tồn kho: tồn, đang giữ cho đơn hàng, khả dụng, theo từng kho
class StockScreen extends StatefulWidget {
  const StockScreen({super.key});

  @override
  State<StockScreen> createState() => _StockScreenState();
}

class _StockScreenState extends State<StockScreen> {
  final search = TextEditingController();
  String q = '';

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Tồn kho')),
        body: Column(children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 12, 16, 4),
            child: TextField(
              controller: search,
              textInputAction: TextInputAction.search,
              onSubmitted: (v) => setState(() => q = v.trim()),
              decoration: InputDecoration(
                hintText: 'Mã / tên hàng',
                prefixIcon: const Icon(Icons.search),
                suffixIcon: IconButton(icon: const Icon(Icons.arrow_forward), onPressed: () => setState(() => q = search.text.trim())),
              ),
            ),
          ),
          Expanded(
            child: Loader<List<Map<String, dynamic>>>(
              key: ValueKey(q),
              load: () => api.list('mobile/v1/stock', {'q': q}),
              builder: (context, rows, reload) => [
                if (rows.isEmpty) const Empty('Không có hàng hoá phù hợp.', icon: Icons.inventory_2_outlined),
                for (final r in rows)
                  ExpansionTile(
                    leading: Icon(Icons.inventory_2, color: r['low'] == true ? red : green),
                    title: Text('${r['name']}'),
                    subtitle: Text('${r['code']} · khả dụng ${qty(r['available'])} ${r['unit']}${(r['reserved'] as num? ?? 0) > 0 ? ' · đang giữ ${qty(r['reserved'])}' : ''}'),
                    trailing: Text(qty(r['onHand']), style: TextStyle(fontWeight: FontWeight.w700, color: r['low'] == true ? red : ink)),
                    children: [
                      for (final w in (r['warehouses'] as List).cast<Map<String, dynamic>>())
                        ListTile(dense: true, title: Text('${w['name']}'), trailing: Text(qty(w['qty']))),
                      if ((r['warehouses'] as List).isEmpty) const ListTile(dense: true, title: Text('Hết hàng ở mọi kho.')),
                      if (r['minStock'] != null) ListTile(dense: true, title: const Text('Tồn tối thiểu'), trailing: Text(qty(r['minStock']))),
                    ],
                  ),
              ],
            ),
          ),
        ]),
      );
}

/// Phiếu giao cần giao: gọi người nhận, ghi khách đã nhận kèm ảnh biên bản
class DeliveriesScreen extends StatelessWidget {
  const DeliveriesScreen({super.key});

  Future<void> delivered(BuildContext context, Map<String, dynamic> d, VoidCallback reload) async {
    final ok = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => DeliveredForm(delivery: d)));
    if (ok == true) reload();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Giao hàng')),
        body: Loader<List<Map<String, dynamic>>>(
          load: () => api.list('mobile/v1/deliveries'),
          builder: (context, rows, reload) => [
            if (rows.isEmpty) const Empty('Không có phiếu giao nào cần giao.', icon: Icons.local_shipping_outlined),
            for (final d in rows)
              AppCard(
                margin: const EdgeInsets.fromLTRB(16, 10, 16, 0),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(children: [
                    Icon(Icons.local_shipping, color: d['status'] == 'Shipped' ? sky : amber),
                    const SizedBox(width: 8),
                    Expanded(child: Text('${d['number']} · ${d['customer'] ?? ''}', style: const TextStyle(fontWeight: FontWeight.w700))),
                    Text(d['status'] == 'Shipped' ? 'Đang giao' : 'Chờ xuất kho', style: TextStyle(color: d['status'] == 'Shipped' ? sky : amber, fontWeight: FontWeight.w600)),
                  ]),
                  const SizedBox(height: 6),
                  Text('Đơn ${d['order']} · ${d['warehouse'] ?? ''} · ${date(d['plannedDate'])}', style: const TextStyle(color: muted)),
                  if (d['address'] != null) Text('${d['address']}'),
                  for (final l in (d['lines'] as List).cast<Map<String, dynamic>>()) Text('• ${l['description']}: ${qty(l['quantity'])} ${l['unit'] ?? ''}'),
                  const SizedBox(height: 8),
                  Row(children: [
                    if (d['phone'] != null)
                      TextButton.icon(onPressed: () => openLink(context, 'tel', '${d['phone']}'), icon: const Icon(Icons.call), label: Text('${d['receiver'] ?? 'Gọi'}')),
                    const Spacer(),
                    if (api.can('Orders.Edit')) FilledButton.icon(onPressed: () => delivered(context, d, reload), icon: const Icon(Icons.check), label: const Text('Đã giao')),
                  ]),
                ]),
              ),
            const SizedBox(height: 16),
          ],
        ),
      );
}

class DeliveredForm extends StatefulWidget {
  const DeliveredForm({super.key, required this.delivery});
  final Map<String, dynamic> delivery;

  @override
  State<DeliveredForm> createState() => _DeliveredFormState();
}

class _DeliveredFormState extends State<DeliveredForm> {
  late final receiver = TextEditingController(text: widget.delivery['receiver'] as String? ?? '');
  final note = TextEditingController();
  XFile? photo;
  bool busy = false;

  Future<void> pick(ImageSource source) async {
    try {
      final f = await ImagePicker().pickImage(source: source, maxWidth: 1600, maxHeight: 1600, imageQuality: 70);
      if (f != null) setState(() => photo = f);
    } catch (_) {
      if (mounted) toast(context, 'Không mở được máy ảnh / thư viện ảnh.');
    }
  }

  Future<void> save() async {
    setState(() => busy = true);
    Map<String, dynamic>? image;
    if (photo != null) image = {'fileName': photo!.name, 'base64': base64Encode(await photo!.readAsBytes())};
    if (!mounted) return;
    final ok = await run(
      context,
      () => api.post('mobile/v1/deliveries/${widget.delivery['id']}/delivered', {'receivedBy': receiver.text.trim(), 'note': note.text.trim(), 'photo': image}),
      'Đã ghi nhận giao hàng.',
    );
    if (!mounted) return;
    setState(() => busy = false);
    if (ok) Navigator.pop(context, true);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: Text('Giao ${widget.delivery['number']}')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Text('${widget.delivery['customer'] ?? ''}', style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 16)),
          if (widget.delivery['status'] != 'Shipped')
            const Padding(padding: EdgeInsets.only(top: 6), child: Text('Phiếu chưa xuất kho – hệ thống sẽ xuất kho khi ghi đã giao.', style: TextStyle(color: amber))),
          const SizedBox(height: 12),
          TextField(controller: receiver, maxLength: 100, decoration: const InputDecoration(labelText: 'Người nhận hàng', border: OutlineInputBorder())),
          TextField(controller: note, maxLength: 300, minLines: 2, maxLines: 4, decoration: const InputDecoration(labelText: 'Ghi chú (tình trạng hàng, thiếu / hỏng…)', border: OutlineInputBorder())),
          Row(children: [
            Expanded(child: OutlinedButton.icon(onPressed: () => pick(ImageSource.camera), icon: const Icon(Icons.photo_camera), label: const Text('Chụp biên bản'))),
            const SizedBox(width: 8),
            Expanded(child: OutlinedButton.icon(onPressed: () => pick(ImageSource.gallery), icon: const Icon(Icons.photo_library), label: const Text('Chọn ảnh'))),
          ]),
          if (photo != null)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.image, color: green),
              title: Text(photo!.name, overflow: TextOverflow.ellipsis),
              trailing: IconButton(icon: const Icon(Icons.close), onPressed: () => setState(() => photo = null)),
            ),
          const SizedBox(height: 16),
          FilledButton(onPressed: busy ? null : save, child: const Text('Xác nhận đã giao')),
        ]),
      );
}
