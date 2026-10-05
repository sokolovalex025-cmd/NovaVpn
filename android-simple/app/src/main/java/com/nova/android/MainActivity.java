package com.nova.android;

import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.FileProvider;

import com.google.android.material.button.MaterialButton;
import com.google.android.material.card.MaterialCardView;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.switchmaterial.SwitchMaterial;
import com.journeyapps.barcodescanner.ScanContract;
import com.journeyapps.barcodescanner.ScanOptions;
import com.nova.android.core.OvpnProfileParser;
import com.nova.android.core.ProfileStore;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends AppCompatActivity {
    private static final String PREFS = "nova_profiles";
    private static final String KEY_LIST = "list";
    private static final String KEY_AUTOCONNECT = "autoconnect";

    private final ArrayList<ProfileStore.Profile> servers = new ArrayList<>();
    private final ExecutorService executor = Executors.newCachedThreadPool();
    private final Map<String, Integer> pingCache = new HashMap<>();

    private LinearLayout list;
    private TextView status;
    private TextView selected;
    private ActivityResultLauncher<String[]> filePicker;
    private ActivityResultLauncher<ScanOptions> qrScanner;
    private boolean handledImport;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        filePicker = registerForActivityResult(new ActivityResultContracts.OpenDocument(), this::onFile);
        qrScanner = registerForActivityResult(new ScanContract(), result -> {
            if (result.getContents() != null) importTextOrUrl(result.getContents(), "QR");
        });
        load();
        buildUi();
        handleIntent(getIntent());
        if (!handledImport && getPreferences(MODE_PRIVATE).getBoolean(KEY_AUTOCONNECT, false) && !servers.isEmpty()) {
            selected.postDelayed(this::connectBest, 350);
        }
    }

    @Override protected void onDestroy() {
        executor.shutdownNow();
        super.onDestroy();
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        handleIntent(intent);
    }

    private int dp(int v) { return Math.round(v * getResources().getDisplayMetrics().density); }
    private TextView tv(String text, float size) {
        TextView t = new TextView(this); t.setText(text); t.setTextSize(size); t.setTextColor(Color.WHITE); return t;
    }
    private MaterialButton button(String text) {
        MaterialButton b = new MaterialButton(this); b.setText(text); b.setTextSize(14); b.setAllCaps(false); b.setMinHeight(dp(52)); return b;
    }

    private void buildUi() {
        ScrollView scroll = new ScrollView(this); scroll.setFillViewport(true);
        LinearLayout root = new LinearLayout(this); root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(18), dp(18), dp(18), dp(28)); root.setBackgroundColor(Color.rgb(8,10,16)); scroll.addView(root);

        LinearLayout top = new LinearLayout(this); top.setGravity(Gravity.CENTER_VERTICAL);
        TextView logo = tv("NOVA", 28); logo.setTextColor(Color.rgb(124,92,255));
        top.addView(logo, new LinearLayout.LayoutParams(0, dp(48), 1));
        MaterialButton settings = button("⚙"); settings.setOnClickListener(v -> showSettings());
        top.addView(settings, new LinearLayout.LayoutParams(dp(54), dp(52))); root.addView(top);

        status = tv("Готово к подключению", 14); status.setTextColor(Color.LTGRAY); root.addView(status);
        selected = tv("Выберите сервер", 18); selected.setGravity(Gravity.CENTER); selected.setPadding(0,dp(8),0,dp(8)); root.addView(selected);

        MaterialButton connect = button("ПОДКЛЮЧИТЬ"); connect.setTextSize(17); connect.setBackgroundColor(Color.rgb(124,92,255));
        connect.setOnClickListener(v -> connectBest()); root.addView(connect, new LinearLayout.LayoutParams(-1, dp(64)));

        TextView add = tv("Добавить конфигурацию", 16); add.setPadding(0,dp(22),0,dp(8)); root.addView(add);
        LinearLayout actions = new LinearLayout(this); actions.setOrientation(LinearLayout.HORIZONTAL);
        String[] labels = {"＋ Файл","📋 Буфер","↗ URL","▣ QR"};
        for (int i=0;i<labels.length;i++) {
            MaterialButton b = button(labels[i]); final int index=i;
            b.setOnClickListener(v -> {
                if(index==0) filePicker.launch(new String[]{"application/x-openvpn-profile","application/ovpn","text/plain","*/*"});
                else if(index==1) paste(); else if(index==2) urlDialog();
                else { ScanOptions o=new ScanOptions(); o.setPrompt("Наведите камеру на ссылку или .ovpn"); o.setBeepEnabled(false); qrScanner.launch(o); }
            });
            LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(0,dp(54),1); if(i>0) lp.setMargins(dp(5),0,0,0); actions.addView(b,lp);
        }
        root.addView(actions);

        TextView title=tv("Серверы",20); title.setPadding(0,dp(22),0,dp(8)); root.addView(title);
        list=new LinearLayout(this); list.setOrientation(LinearLayout.VERTICAL); root.addView(list);
        TextView foot=tv("NOVA упрощает управление .ovpn. Подключение выполняет установленный OpenVPN-клиент.",12);
        foot.setTextColor(Color.GRAY); foot.setPadding(0,dp(22),0,0); root.addView(foot);
        setContentView(scroll); render();
    }

    private void render() {
        if(list==null) return; list.removeAllViews();
        if(servers.isEmpty()) { TextView e=tv("Пока нет серверов.\nИмпортируйте .ovpn — NOVA сама добавит его в список.",14); e.setTextColor(Color.GRAY); e.setPadding(dp(12),dp(18),dp(12),dp(18)); list.addView(e); return; }
        for(ProfileStore.Profile server:servers) {
            MaterialCardView card=new MaterialCardView(this); card.setCardBackgroundColor(Color.rgb(18,21,30)); card.setRadius(dp(16)); card.setContentPadding(dp(14),dp(8),dp(8),dp(8));
            LinearLayout row=new LinearLayout(this); row.setGravity(Gravity.CENTER_VERTICAL);
            LinearLayout names=new LinearLayout(this); names.setOrientation(LinearLayout.VERTICAL);
            names.addView(tv((server.favorite?"★  ":"☆  ")+server.name,16));
            String endpoint=server.host.isEmpty()?"OpenVPN профиль":server.host+":"+server.port;
            int cached=serverPing(server.host); String ping=cached<0?"ping —":"ping "+cached+" ms";
            TextView host=tv(endpoint+"  •  "+ping,12); host.setTextColor(Color.GRAY); names.addView(host);
            row.addView(names,new LinearLayout.LayoutParams(0,-2,1));
            MaterialButton go=button("Подключить"); go.setOnClickListener(v->openProfile(server)); row.addView(go);
            row.setOnLongClickListener(v->{serverMenu(server);return true;}); card.addView(row); list.addView(card,new LinearLayout.LayoutParams(-1,dp(88)));
        }
    }

    private int serverPing(String host) { synchronized (pingCache) { Integer value=pingCache.get(host); return value==null?-1:value; } }

    private void refreshPings() {
        if(servers.isEmpty()) return; status.setText("Проверяю серверы…");
        executor.execute(() -> { for(ProfileStore.Profile server:servers) { if(!server.host.isEmpty()) { int ms=measureHost(server.host); synchronized(pingCache){pingCache.put(server.host,ms);} } }
            runOnUiThread(()->{status.setText("Готово");render();}); });
    }

    private int measureHost(String host) {
        long start=System.currentTimeMillis(); try { InetAddress address=InetAddress.getByName(host); if(address.isReachable(1200)) return (int)Math.max(1,System.currentTimeMillis()-start); } catch(Exception ignored){} return -1;
    }

    private void serverMenu(ProfileStore.Profile server) {
        String favorite=server.favorite?"Убрать из избранного":"Добавить в избранное";
        String[] items={favorite,"Проверить ping","Переименовать","Удалить"};
        new MaterialAlertDialogBuilder(this).setItems(items,(dialog,which)->{
            if(which==0){int index=servers.indexOf(server);servers.set(index,new ProfileStore.Profile(server.name,server.host,server.port,server.profile,!server.favorite));save();render();}
            else if(which==1) checkOnePing(server); else if(which==2) rename(server); else {servers.remove(server);save();render();}
        }).show();
    }

    private void checkOnePing(ProfileStore.Profile server) {
        if(server.host.isEmpty()){toast("В профиле не указан remote");return;} status.setText("Проверяю "+server.name+"…");
        executor.execute(()->{int ms=measureHost(server.host);synchronized(pingCache){pingCache.put(server.host,ms);}runOnUiThread(()->{status.setText(ms<0?"Сервер недоступен":"Ping: "+ms+" ms");render();});});
    }

    private void rename(ProfileStore.Profile server) {
        EditText edit=new EditText(this);edit.setText(server.name);edit.setSingleLine();
        new MaterialAlertDialogBuilder(this).setTitle("Название сервера").setView(edit).setPositiveButton("Сохранить",(d,w)->{
            String name=edit.getText().toString().trim(); if(name.isEmpty()){toast("Название не может быть пустым");return;}
            int index=servers.indexOf(server);servers.set(index,new ProfileStore.Profile(name,server.host,server.port,server.profile,server.favorite));save();render();
        }).setNegativeButton("Отмена",null).show();
    }

    private void connectBest() {
        if(servers.isEmpty()){toast("Сначала добавьте .ovpn");return;} status.setText("Выбираю лучший сервер…");
        executor.execute(()->{ProfileStore.Profile best=null;long bestMs=Long.MAX_VALUE;
            for(ProfileStore.Profile server:servers){if(server.host.isEmpty())continue;long start=System.currentTimeMillis();try{InetAddress address=InetAddress.getByName(server.host);if(address.isReachable(1200)){long ms=Math.max(1,System.currentTimeMillis()-start);synchronized(pingCache){pingCache.put(server.host,(int)ms);}if(server.favorite)ms-=5;if(ms<bestMs){bestMs=ms;best=server;}}}catch(Exception ignored){}}
            ProfileStore.Profile chosen=best!=null?best:servers.get(0);runOnUiThread(()->{selected.setText("● "+chosen.name);status.setText("Открываю OpenVPN…");openProfile(chosen);}); });
    }

    private void openProfile(ProfileStore.Profile server) {
        try { File dir=new File(getFilesDir(),"profiles");if(!dir.exists()&&!dir.mkdirs())throw new IOException("mkdir"); File file=new File(dir,safe(server.name)+".ovpn");
            try(FileOutputStream out=new FileOutputStream(file)){out.write(server.profile.getBytes(StandardCharsets.UTF_8));}
            Uri uri=FileProvider.getUriForFile(this,getPackageName()+".fileprovider",file);Intent intent=new Intent(Intent.ACTION_VIEW,uri);intent.setDataAndType(uri,"application/x-openvpn-profile");intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            try{intent.setPackage("de.blinkt.openvpn");startActivity(intent);}catch(Exception ignored){intent.setPackage(null);startActivity(Intent.createChooser(intent,"Открыть в OpenVPN"));}
        } catch(Exception e){toast("Не удалось открыть профиль");}
    }

    private void onFile(Uri uri){if(uri==null)return;try(InputStream in=getContentResolver().openInputStream(uri)){if(in==null)throw new IOException("empty");importProfile(read(in),nameFromUri(uri));}catch(Exception e){toast("Не удалось импортировать .ovpn");}}

    private void paste(){ClipboardManager clipboard=(ClipboardManager)getSystemService(Context.CLIPBOARD_SERVICE);if(clipboard.hasPrimaryClip()&&clipboard.getPrimaryClip().getItemCount()>0)importTextOrUrl(clipboard.getPrimaryClip().getItemAt(0).coerceToText(this).toString(),"Буфер");else toast("Буфер обмена пуст");}

    private void importTextOrUrl(String value,String source){value=value.trim();if(value.startsWith("http://")||value.startsWith("https://")){status.setText("Скачиваю конфигурацию…");final String url=value;executor.execute(()->{HttpURLConnection connection=null;try{connection=(HttpURLConnection)new URL(url).openConnection();connection.setConnectTimeout(8000);connection.setReadTimeout(12000);connection.setInstanceFollowRedirects(true);int code=connection.getResponseCode();if(code<200||code>=300)throw new IOException("HTTP "+code);long length=connection.getContentLengthLong();if(length>2000000L)throw new IOException("too large");String text=read(connection.getInputStream());if(text.length()>2000000)throw new IOException("too large");runOnUiThread(()->importProfile(text,"NOVA Server"));}catch(Exception e){runOnUiThread(()->toast("Не удалось скачать конфигурацию"));}finally{if(connection!=null)connection.disconnect();}});}else importProfile(value,source);}

    private void importProfile(String text,String filename){try{OvpnProfileParser.Result parsed=OvpnProfileParser.parse(text,filename);int existing=-1;for(int i=0;i<servers.size();i++){ProfileStore.Profile s=servers.get(i);if(s.host.equals(parsed.host)&&s.port==parsed.port){existing=i;break;}}ProfileStore.Profile profile=new ProfileStore.Profile(parsed.suggestedName,parsed.host,parsed.port,text,existing>=0&&servers.get(existing).favorite);if(existing>=0)servers.set(existing,profile);else servers.add(profile);save();render();selected.setText("● "+parsed.suggestedName);status.setText("Профиль добавлен");}catch(Exception e){toast("Это не похоже на OpenVPN .ovpn");}}

    private void urlDialog(){EditText edit=new EditText(this);edit.setHint("https://…/server.ovpn");edit.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_URI);new MaterialAlertDialogBuilder(this).setTitle("Ссылка на .ovpn").setView(edit).setPositiveButton("Добавить",(d,w)->importTextOrUrl(edit.getText().toString(),"URL")).setNegativeButton("Отмена",null).show();}

    private void showSettings(){LinearLayout box=new LinearLayout(this);box.setOrientation(LinearLayout.VERTICAL);box.setPadding(dp(8),0,dp(8),0);SwitchMaterial auto=new SwitchMaterial(this);auto.setText("Автоподключение при запуске NOVA");auto.setChecked(getPreferences(MODE_PRIVATE).getBoolean(KEY_AUTOCONNECT,false));box.addView(auto);TextView engine=tv("\nVPN-движок: установленный OpenVPN Android.\nNOVA отвечает за импорт, список серверов и удобный запуск профилей.",13);engine.setTextColor(Color.LTGRAY);box.addView(engine);new MaterialAlertDialogBuilder(this).setTitle("Настройки NOVA").setView(box).setPositiveButton("Сохранить",(d,w)->getPreferences(MODE_PRIVATE).edit().putBoolean(KEY_AUTOCONNECT,auto.isChecked()).apply()).setNeutralButton("Проверить ping",(d,w)->refreshPings()).setNegativeButton("Закрыть",null).show();}

    private void handleIntent(Intent intent){if(intent==null)return;Uri uri=intent.getData();if(uri==null)return;if("nova".equals(uri.getScheme())){String url=uri.getQueryParameter("url");if(url!=null){handledImport=true;importTextOrUrl(url,"URL");}return;}if("https".equals(uri.getScheme())&&"/import".equals(uri.getPath())&&uri.getQueryParameter("url")!=null){handledImport=true;importTextOrUrl(uri.getQueryParameter("url"),"URL");return;}if(Intent.ACTION_VIEW.equals(intent.getAction()))onFile(uri);}

    private void load(){String encoded=getSharedPreferences(PREFS,MODE_PRIVATE).getString(KEY_LIST,"");servers.clear();servers.addAll(ProfileStore.decode(encoded));}
    private void save(){getSharedPreferences(PREFS,MODE_PRIVATE).edit().putString(KEY_LIST,ProfileStore.encode(servers)).apply();}
    private String read(InputStream in)throws IOException{ByteArrayOutputStream out=new ByteArrayOutputStream();byte[] buffer=new byte[8192];int n;while((n=in.read(buffer))!=-1){out.write(buffer,0,n);if(out.size()>2000000)throw new IOException("too large");}return out.toString(StandardCharsets.UTF_8.name());}
    private String nameFromUri(Uri uri){String name=uri.getLastPathSegment();return name==null?"server.ovpn":name;}
    private String safe(String value){String result=value.replaceAll("[^a-zA-Z0-9._-]","_");return result.isEmpty()?"server":result;}
    private void toast(String text){Toast.makeText(this,text,Toast.LENGTH_LONG).show();}
}
