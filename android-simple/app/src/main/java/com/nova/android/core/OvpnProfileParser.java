package com.nova.android.core;
import java.util.regex.*;
public final class OvpnProfileParser {
 private static final Pattern REMOTE=Pattern.compile("(?m)^\\s*remote\\s+([^\\s#]+)(?:\\s+(\\d+))?.*$");
 public static final class Result { public final String host; public final int port; public final String suggestedName; Result(String h,int p,String n){host=h;port=p;suggestedName=n;} }
 public static Result parse(String text,String filename){
  if(text==null||text.trim().isEmpty()) throw new IllegalArgumentException("Empty OpenVPN profile");
  Matcher m=REMOTE.matcher(text); String host=""; int port=1194;
  if(m.find()){host=m.group(1); if(m.group(2)!=null) port=Integer.parseInt(m.group(2));}
  String n=host.isEmpty()?clean(filename):host; return new Result(host,port,n);
 }
 private static String clean(String f){if(f==null||f.trim().isEmpty())return "NOVA Server";String n=f.replaceFirst("(?i)\\.ovpn$","").trim();return n.isEmpty()?"NOVA Server":n;}
}
