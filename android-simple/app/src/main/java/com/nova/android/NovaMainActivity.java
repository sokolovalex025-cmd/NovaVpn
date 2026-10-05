package com.nova.android;

import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.net.VpnService;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.widget.*;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AppCompatActivity;
import com.google.android.material.button.MaterialButton;
import com.google.android.material.card.MaterialCardView;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.journeyapps.barcodescanner.ScanContract;
import com.journeyapps.barcodescanner.ScanOptions;
import com.nova.android.core.OvpnProfileParser;
import com.nova.android.core.ProfileStore;
import java.io.*;
import java.util.ArrayList;
import java.util.concurrent.Executors;

public final class NovaMainActivity extends AppCompatActivity {
    private final ArrayList<ProfileStore.Profile> profiles=new ArrayList<>();
    private final java.util.concurrent.ExecutorService executor=Executors.newCachedThreadPool();
    private LinearLayout list; private TextView status,selected; private ProfileStore.Profile pending;
    private ActivityResultLauncher<String[]> picker; private ActivityResultLauncher<ScanOptions> scanner; private ActivityResultLauncher<Intent> vpnPermission;
    private int dp(int v){return Math.round(v*getResources().getDisplayMetrics().density);}
    private TextView text(String s,float z){TextView v=new TextView(this);v.setText(s);v.setTextSize(z);v.setTextColor(0xfff5f5f7);return v;}
    private MaterialButton button(String s){MaterialButton b=new MaterialButton(this);b.setText(s);b.setAllCaps(false);b.setMinHeight(dp(52));return b;}
    @Override public void onCreate(Bundle state){super.onCreate(state);picker=registerForActivityResult(new ActivityResultContracts.OpenDocument(),this::file);scanner=registerForActivityResult(new ScanContract(),r->{if(r.getContents()!=null)importValue(r.getContents(),"QR");});vpnPermission=registerForActivityResult(new ActivityResultContracts.StartActivityForResult(),r->{if(r.getResultCode()==RESULT_OK&&pending!=null)startNative(pending);else status.setText("VPN-разрешение отменено");});load();ui();handle(getIntent());}
    @Override protected void onDestroy(){executor.shutdownNow();super.onDestroy();}
    private void ui(){ScrollView scroll=new ScrollView(this);LinearLayout root=new LinearLayout(this);root.setOrientation(LinearLayout.VERTICAL);root.setPadding(dp(18),dp(18),dp(18),dp(28));root.setBackgroundColor(0xff080a10);scroll.addView(root);LinearLayout header=new LinearLayout(this);header.setGravity(Gravity.CENTER_VERTICAL);TextView logo=text("NOVA",29);logo.setTextColor(0xff7c5cff);header.addView(logo,new LinearLayout.LayoutParams(0,dp(52),1));MaterialButton gear=button("⚙");gear.setOnClickListener(v->settings());header.addView(gear,new LinearLayout.LayoutParams(dp(54),dp(52)));root.addView(header);status=text("Готово к подключению",14);status.setTextColor(0xffb7b7c0);root.addView(status);selected=text("Выберите сервер",19);selected.setGravity(Gravity.CENTER);root.addView(selected);MaterialButton connect=button("ПОДКЛЮЧИТЬ");connect.setTextSize(17);connect.setBackgroundColor(0xff7c5cff);connect.setOnClickListener(v->connectBest());root.addView(connect,new LinearLayout.LayoutParams(-1,dp(64)));TextView add=text("Добавить конфигурацию",16);add.setPadding(0,dp(22),0,dp(8));root.addView(add);LinearLayout actions=new LinearLayout(this);String[] names={"＋ Файл","📋 Буфер","↗ URL","▣ QR"};for(int i=0;i<names.length;i++){MaterialButton b=button(names[i]);final int k=i;b.setOnClickListener(v->{if(k==0)picker.launch(new String[]{"application/x-openvpn-profile","application/ovpn","text/plain","*/*"});else if(k==1)paste();else if(k==2)url();else{ScanOptions o=new ScanOptions();o.setBeepEnabled(false);o.setPrompt("Наведите камеру на QR");scanner.launch(o);}});LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(0,dp(54),1);if(i>0)lp.setMargins(dp(5),0,0,0);actions.addView(b,lp);}root.addView(actions);TextView title=text("Серверы",20);title.setPadding(0,dp(22),0,dp(8));root.addView(title);list=new LinearLayout(this);list.setOrientation(LinearLayout.VERTICAL);root.addView(list);TextView hint=text("Встроенный VPN-движок NOVA • Android VpnService",12);hint.setTextColor(0xff777783);hint.setPadding(0,dp(22),0,0);root.addView(hint);setContentView(scroll);render();}
    private void render(){list.removeAllViews();if(profiles.isEmpty()){TextView e=text("Пока нет серверов.\nДобавьте .ovpn через файл, буфер, URL или QR.",14);e.setTextColor(0xff777783);e.setPadding(dp(12),dp(18),dp(12),dp(18));list.addView(e);return;}for(ProfileStore.Profile p:profiles){MaterialCardView card=new MaterialCardView(this);card.setCardBackgroundColor(0xff12151e);card.setRadius(dp(16));card.setContentPadding(dp(12),dp(7),dp(7),dp(7));LinearLayout row=new LinearLayout(this);row.setGravity(Gravity.CENTER_VERTICAL);LinearLayout names=new LinearLayout(this);names.setOrientation(LinearLayout.VERTICAL);names.addView(text((p.favorite?"★ ":"☆ ")+p.name,16));TextView host=text(p.host.isEmpty()?"OpenVPN профиль":p.host+":"+p.port,12);host.setTextColor(0xff777783);names.addView(host);row.addView(names,new LinearLayout.LayoutParams(0,-2,1));MaterialButton go=button("Подключить");go.setOnClickListener(v->prepareNative(p));row.addView(go);row.setOnLongClickListener(v->{menu(p);return true;});card.addView(row);list.addView(card,new LinearLayout.LayoutParams(-1,dp(86)));}}
    private void menu(ProfileStore.Profile p){String fav=p.favorite?"Убрать из избранного":"В избранное";new MaterialAlertDialogBuilder(this).setItems(new String[]{fav,"Переименовать","Удалить"},(d,w)->{if(w==0){int i=profiles.indexOf(p);profiles.set(i,new ProfileStore.Profile(p.name,p.host,p.port,p.profile,!p.favorite));save();render();}else if(w==1)rename(p);else{profiles.remove(p);save();render();}}).show();}
    private void rename(ProfileStore.Profile p){EditText e=new EditText(this);e.setText(p.name);e.setSingleLine();new MaterialAlertDialogBuilder(this).setTitle("Название сервера").setView(e).setPositiveButton("Сохранить",(d,w)->{String n=e.getText().toString().trim();if(n.isEmpty()){toast("Название пустое");return;}int i=profiles.indexOf(p);profiles.set(i,new ProfileStore.Profile(n,p.host,p.port,p.profile,p.favorite));save();render();}).setNegativeButton("Отмена",null).show();}
    private void connectBest(){if(profiles.isEmpty()){toast("Сначала добавьте .ovpn");return;}status.setText("Выбираю сервер…");executor.execute(()->{ProfileStore.Profile best=profiles.get(0);long bestMs=Long.MAX_VALUE;for(ProfileStore.Profile p:profiles){if(p.host.isEmpty())continue;long t=System.currentTimeMillis();try{if(java.net.InetAddress.getByName(p.host).isReachable(1200)){long ms=Math.max(1,System.currentTimeMillis()-t)-(p.favorite?5:0);if(ms<bestMs){bestMs=ms;best=p;}}}catch(Exception ignored){}}ProfileStore.Profile chosen=best;runOnUiThread(()->{selected.setText("● "+chosen.name);prepareNative(chosen);});});}
    private void prepareNative(ProfileStore.Profile p){pending=p;Intent prepare=VpnService.prepare(this);if(prepare!=null)vpnPermission.launch(prepare);else startNative(p);}
    private void startNative(ProfileStore.Profile p){Intent i=new Intent(this,NovaVpnService.class);i.setAction(NovaVpnService.ACTION_START);i.putExtra(NovaVpnService.EXTRA_PROFILE,p.profile);try{androidx.core.content.ContextCompat.startForegroundService(this,i);status.setText("Запускаю встроенный VPN…");}catch(Exception e){toast("Не удалось запустить VPN");}}
    private void file(Uri u){if(u==null)return;try(InputStream in=getContentResolver().openInputStream(u)){if(in==null)throw new IOException();importProfile(read(in),u.getLastPathSegment());}catch(Exception e){toast("Не удалось прочитать .ovpn");}}
    private void paste(){ClipboardManager c=(ClipboardManager)getSystemService(Context.CLIPBOARD_SERVICE);if(c.hasPrimaryClip())importValue(c.getPrimaryClip().getItemAt(0).coerceToText(this).toString(),"Буфер");else toast("Буфер пуст");}
    private void url(){EditText e=new EditText(this);e.setHint("https://…/server.ovpn");e.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);new MaterialAlertDialogBuilder(this).setTitle("URL конфигурации").setView(e).setPositiveButton("Добавить",(d,w)->importValue(e.getText().toString(),"URL")).setNegativeButton("Отмена",null).show();}
    private void importValue(String value,String source){value=value.trim();if(value.startsWith("http://")||value.startsWith("https://")){final String url=value;status.setText("Скачиваю…");executor.execute(()->{try{java.net.HttpURLConnection c=(java.net.HttpURLConnection)new java.net.URL(url).openConnection();c.setConnectTimeout(8000);c.setReadTimeout(12000);c.setInstanceFollowRedirects(true);if(c.getResponseCode()<200||c.getResponseCode()>=300)throw new IOException();String t=read(c.getInputStream());if(t.length()>2000000)throw new IOException();runOnUiThread(()->importProfile(t,"NOVA Server"));}catch(Exception e){runOnUiThread(()->toast("Не удалось скачать"));}});}else importProfile(value,source);}
    private void importProfile(String raw,String filename){try{OvpnProfileParser.Result r=OvpnProfileParser.parse(raw,filename);int same=-1;for(int i=0;i<profiles.size();i++)if(profiles.get(i).host.equals(r.host)&&profiles.get(i).port==r.port)same=i;ProfileStore.Profile p=new ProfileStore.Profile(r.suggestedName,r.host,r.port,raw,same>=0&&profiles.get(same).favorite);if(same>=0)profiles.set(same,p);else profiles.add(p);save();render();status.setText("Профиль добавлен");}catch(Exception e){toast("Нужен OpenVPN .ovpn профиль");}}
    private String read(InputStream in)throws IOException{ByteArrayOutputStream b=new ByteArrayOutputStream();byte[] q=new byte[8192];int n;while((n=in.read(q))!=-1){b.write(q,0,n);if(b.size()>2000000)throw new IOException();}return b.toString("UTF-8");}
    private void load(){profiles.clear();profiles.addAll(ProfileStore.decode(getPreferences(MODE_PRIVATE).getString("profiles","")));}
    private void save(){getPreferences(MODE_PRIVATE).edit().putString("profiles",ProfileStore.encode(profiles)).apply();}
    private void settings(){new MaterialAlertDialogBuilder(this).setTitle("NOVA").setMessage("Встроенный OpenVPN-compatible engine\nAndroid VpnService\n\nИмпорт: файл • буфер • URL • QR").setPositiveButton("OK",null).show();}
    private void handle(Intent i){if(i==null||i.getData()==null)return;Uri u=i.getData();if("nova".equals(u.getScheme())){String x=u.getQueryParameter("url");if(x!=null)importValue(x,"URL");}}
    private void toast(String s){Toast.makeText(this,s,Toast.LENGTH_LONG).show();}
}
