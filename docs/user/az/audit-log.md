# Audit jurnalı: kim nəyi dəyişib

## Məqsəd

Şirkətinizin audit jurnalını ekranda oxumaq, süzmək və yükləmək (veb tətbiq: GH #306).

## İlkin şərtlər

- Daxil olmuş sessiya ([getting-started](getting-started.md)).
- `audit.entries.read` icazəsi (ilkin rollar: Administrator və Mühasib).

## Jurnalı oxumaq

1. **Tənzimləmələr > Audit jurnalı** açın (**Sistem** qrupunda). Bütün dövrün qeydləri, ən yenisindən başlayaraq, 50-50 göstərilir.
2. Hər qeyd bir sətirdir: tarix və vaxt, istifadəçinin e-poçtu (və ya ID-si; istifadəçi yoxdursa "Sistem"), əməliyyat, qeyd növü, qeyd ID-sinin əvvəli və dəyişən sahələrin adları.
3. Sətri açmaq üçün üzərinə klikləyin (və ya → yaxud Enter basın): **Sahə / Əvvəlki / Yeni** cədvəli, tam qeyd ID-si və həmin qeydə aid bütün yazıları göstərən **Bu qeydin bütün tarixçəsi** görünür. ← sətri bağlayır, ↑ və ↓ sətirlər arasında keçir. Boş dəyər "—", şəxsi dəyərin yerində isə "şəxsi məlumat — gizlədilib" yazılır.
4. Köhnə qeydlər üçün **Daha çox göstər** düyməsini basın.

## Süzmək

1. **Qeyd növü**, **Qeyd ID-si**, **İstifadəçi** və **Əməliyyat** sahələrindən istənilənini doldurun, sonra **Tətbiq et** basın. Yazılan filtrlər bu düymə basılana qədər işləmir.
2. **İstifadəçi** şirkət üzvlərinin e-poçtla siyahısıdır, deaktiv edilənlər də daxil olmaqla. Gözləyən və ya geri götürülmüş dəvət siyahıda yoxdur. Siyahı yüklənməsə, tam istifadəçi ID-sini yazın.
3. **Dövr** dərhal tətbiq olunur. Günlər şirkətin saat qurşağı ([Tənzimləmələr](settings.md)) ilə götürülür, siyahıdakı vaxtlar da həmin qurşaqdadır; son gün daxildir. Başlanğıc sondan gecdirsə, xəta görünür.
4. **Təmizlə** filtrləri və dövrü sıfırlayır.

## Yükləmək

**CSV** və ya **XLSX** basın. Faylda (`audit-entries.csv` və ya `.xlsx`) yalnız ekrandakı sətirlər yox, tətbiq olunmuş filtrlərə və dövrə uyğun bütün qeydlər olur. Yükləmənin özü də jurnala yazılır. Uğursuz olsa "Fayla yükləmə alınmadı: {reason}" görünür və ekranda qalırsınız. 100 000 və ya daha çox sətir rədd edilir: filtri daraldın.

## Gözlənilən nəticə

Qeydlər filtrə uyğundur. Eyni vaxtda bir neçə sətir açıq ola bilər. Cədvəlin altında göstərilən qeydlərin sayı və "Şəxsi sahələr gizlədilir; şifrə və açarlar ulduzlanır." qeydi var. Heç nə yoxdursa, ekran bunu yazır.

## Məhdudiyyətlər

- Malın maya dəyəri (qəbulda, qalıqda, transferdə, satışda və təchizatçılara ilkin borclarda) `inventory.cost.read` icazəsi olmadan ekranda və faylda `***` kimi görünür. Jurnal yazılışlarının məbləği üçün `ledger.read` lazımdır. Ödənilən pulun məbləği (təchizatçıya ödəniş, xərc, köçürmə, sahibin pulu) üçün `payments.out` lazımdır.
- Qiymət növlərindəki, qiymət təyini sənədlərindəki və məhsul kartındakı qiymətlər (satış qiymətləri də) `inventory.cost.read` icazəsi olmadan `***` kimi görünür. Hazır Administrator və Mühasib rolları bu dəyərlərin hamısını görür.
- Uğursuz giriş cəhdləri və hesab bloklanmaları bu ekranda görünmür: onlar şirkət jurnalından kənarda saxlanılır, ona görə **Əməliyyat** siyahısında yoxdur.
- **Qeyd növü** sahəsində yazdıqca adlar təklif olunur (məsələn, «Giriş sessiyası»); texniki ad da qəbul edilir. **Qeyd ID-si** sərbəst mətndir.

## Tez-tez rast gəlinən xətalar

| Mesaj | Səbəb və həll |
|---|---|
| "Audit jurnalını oxumaq üçün icazəniz yoxdur." | Rolunuzda `audit.entries.read` yoxdur. Administratora müraciət edin. |
| İstifadəçi ID-si ilə bağlı xəta | Yazılan ID tam deyil. Tam istifadəçi ID-sini yazın. |

## Əlaqəli səhifələr

- [api-appendix.md](api-appendix.md) — eyni məlumat API ilə
- [navigation.md](navigation.md)
