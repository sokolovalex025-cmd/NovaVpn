package com.nova.android;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.Intent;
import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.net.LocalSocketAddress;
import android.net.VpnService;
import android.os.Build;
import android.os.IBinder;
import android.os.ParcelFileDescriptor;
import androidx.annotation.Nullable;
import com.nova.android.core.VpnStateMachine;
import java.io.*;
import java.lang.reflect.Method;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class NovaVpnService extends VpnService {
    public static final String ACTION_START="com.nova.android.START";
    public static final String ACTION_STOP="com.nova.android.STOP";
    public static final String EXTRA_PROFILE="profile";
    private static final String CHANNEL="nova_vpn";
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    private final VpnStateMachine state=new VpnStateMachine();
    private Process engine; private LocalServerSocket server; private LocalSocket socket; private ParcelFileDescriptor tun;
    private volatile boolean stopRequested; private volatile String vpnAddress="10.8.0.2"; private volatile int mtu=1500;

    @Override public void onCreate(){super.onCreate();createChannel();}
    @Override public int onStartCommand(Intent intent,int flags,int id){
        if(intent==null)return START_NOT_STICKY;
        if(ACTION_STOP.equals(intent.getAction())){stopEngine();return START_NOT_STICKY;}
        if(ACTION_START.equals(intent.getAction())){String p=intent.getStringExtra(EXTRA_PROFILE);if(p!=null)startEngine(p);}
        return START_STICKY;
    }
    private synchronized void startEngine(String profile){
        if(state.state()==VpnStateMachine.State.CONNECTED||state.state()==VpnStateMachine.State.CONNECTING||state.state()==VpnStateMachine.State.PREPARING)return;
        stopRequested=false;state.start();startForeground(1001,notification("NOVA • подключение…"));
        worker.execute(()->{try{
            File config=new File(getCacheDir(),"active.ovpn");try(FileOutputStream out=new FileOutputStream(config)){out.write(profile.getBytes(StandardCharsets.UTF_8));}
            File binary=new File(getApplicationInfo().nativeLibraryDir,"libopenvpnexec.so");if(!binary.exists())throw new IllegalStateException("native engine missing");
            File mgmt=new File(getCacheDir(),"mgmt.sock");if(mgmt.exists())mgmt.delete();
            LocalSocket bound=new LocalSocket();bound.bind(new LocalSocketAddress(mgmt.getAbsolutePath(),LocalSocketAddress.Namespace.FILESYSTEM));
            server=new LocalServerSocket(bound.getFileDescriptor());state.connecting();
            ProcessBuilder pb=new ProcessBuilder(binary.getAbsolutePath(),"--config",config.getAbsolutePath(),"--management",mgmt.getAbsolutePath(),"unix","--management-client","--management-hold","--management-query-passwords");
            pb.redirectErrorStream(true);engine=pb.start();socket=server.accept();handleManagement();
            if(engine!=null)engine.waitFor();if(!stopRequested&&state.state()!=VpnStateMachine.State.STOPPING){state.failed();stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();}
        }catch(Exception e){try{state.failed();}catch(Exception ignored){}stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();}});
    }
    private void handleManagement() throws Exception{
        InputStream in=socket.getInputStream();OutputStream out=socket.getOutputStream();out.write("version 3\nstate on\n".getBytes(StandardCharsets.UTF_8));out.flush();
        byte[] buf=new byte[8192];StringBuilder pending=new StringBuilder();long deadline=System.currentTimeMillis()+30000;
        while(engine!=null&&!stopRequested){if(System.currentTimeMillis()>deadline)throw new IOException("management timeout");int n=in.read(buf);if(n<0)throw new IOException("management closed");
            FileDescriptor[] fds=socket.getAncillaryFileDescriptors();if(fds!=null)for(FileDescriptor fd:fds)protectDescriptor(fd);
            pending.append(new String(buf,0,n,StandardCharsets.UTF_8));int nl;while((nl=pending.indexOf("\n"))>=0){String line=pending.substring(0,nl).trim();pending.delete(0,nl+1);if(!line.isEmpty())process(line,out);}
            if(state.state()==VpnStateMachine.State.CONNECTING&&tun!=null){state.connected();updateNotification("NOVA • подключено");deadline=Long.MAX_VALUE;}
        }
    }
    private void process(String line,OutputStream out)throws Exception{
        if(line.startsWith(">NEED-OK:")){String body=line.substring(9);int c=body.indexOf(':');String cmd=c>=0?body.substring(0,c):body;String extra=c>=0?body.substring(c+1).trim():"";
            if("IFCONFIG".equals(cmd)){String[] p=extra.split("\\s+");if(p.length>=3){vpnAddress=p[0];try{mtu=Integer.parseInt(p[2]);}catch(Exception ignored){}}need(out,cmd,"ok");}
            else if("IFCONFIG6".equals(cmd)||"ROUTE".equals(cmd)||"ROUTE6".equals(cmd)||"DNSSERVER".equals(cmd)||"DNSDOMAIN".equals(cmd))need(out,cmd,"ok");
            else if("PERSIST_TUN_ACTION".equals(cmd))need(out,cmd,"OPEN_BEFORE_CLOSE");
            else if("OPENTUN".equals(cmd)){if(!"tun".equals(extra))throw new IOException("tap unsupported");establishTun();if(tun==null){need(out,cmd,"cancel");return;}socket.setFileDescriptorsForSend(new FileDescriptor[]{tun.getFileDescriptor()});need(out,cmd,"ok");socket.setFileDescriptorsForSend(null);}
            else need(out,cmd,"cancel");
        }else if(line.startsWith(">STATE:")){String[] p=line.substring(7).split(",",4);if(p.length>=2&&"CONNECTED".equals(p[1])&&tun!=null&&state.state()==VpnStateMachine.State.CONNECTING){state.connected();updateNotification("NOVA • подключено");}}
    }
    private void need(OutputStream out,String cmd,String status)throws IOException{out.write(("needok '"+cmd+"' "+status+"\n").getBytes(StandardCharsets.UTF_8));out.flush();}
    private void establishTun(){if(tun!=null)return;VpnService.Builder b=new VpnService.Builder().setSession("NOVA").setMtu(Math.max(1280,Math.min(1500,mtu))).addAddress(vpnAddress,24).addRoute("0.0.0.0",0).addDnsServer("1.1.1.1");tun=b.establish();}
    private void protectDescriptor(FileDescriptor fd){try{Method m=FileDescriptor.class.getDeclaredMethod("getInt$");m.setAccessible(true);protect((Integer)m.invoke(fd));}catch(Exception ignored){}}
    private synchronized void stopEngine(){stopRequested=true;try{state.stop();}catch(Exception ignored){}if(engine!=null){engine.destroy();engine=null;}try{if(socket!=null)socket.close();}catch(Exception ignored){}try{if(server!=null)server.close();}catch(Exception ignored){}try{if(tun!=null)tun.close();}catch(Exception ignored){}socket=null;server=null;tun=null;stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();}
    @Override public void onDestroy(){stopEngine();worker.shutdownNow();super.onDestroy();}
    @Override public void onRevoke(){stopEngine();super.onRevoke();}
    @Nullable @Override public IBinder onBind(Intent i){return super.onBind(i);}
    private Notification notification(String s){if(Build.VERSION.SDK_INT>=26)return new Notification.Builder(this,CHANNEL).setContentTitle("NOVA").setContentText(s).setSmallIcon(android.R.drawable.stat_sys_warning).setOngoing(true).build();return new Notification.Builder(this).setContentTitle("NOVA").setContentText(s).setSmallIcon(android.R.drawable.stat_sys_warning).setOngoing(true).build();}
    private void createChannel(){if(Build.VERSION.SDK_INT>=26){NotificationManager n=getSystemService(NotificationManager.class);n.createNotificationChannel(new NotificationChannel(CHANNEL,"NOVA VPN",NotificationManager.IMPORTANCE_LOW));}}
    private void updateNotification(String s){startForeground(1001,notification(s));}
}
