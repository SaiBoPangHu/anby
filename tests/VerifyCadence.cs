// Read the actual candidate assembly. No application, CLI, timer or UI is launched.
using System;
using System.IO;
using System.Reflection;
using System.Threading;

internal static class VerifyCadence
{
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly Type Tray = Assembly.LoadFrom(Path.Combine(
        new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Parent.FullName, "AnbyPet.exe"))
        .GetType("AnbyPet.TrayApp", true);
    static readonly Type Poll = Tray.GetNestedType("QuotaPoll", Flags);
    static object Create()
    {
        object obj = Activator.CreateInstance(Poll, true);
        Run(obj, "Observe", true);
        return obj;
    }
    static void Run(object target, string method, params object[] args)
    {
        Poll.GetMethod(method, Flags).Invoke(target, args);
    }
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    static int Pick(long time, object a, object b, bool allowA = true, bool allowB = true)
    {
        return (int)Tray.GetMethod("NextQuota", Flags).Invoke(null, new object[]{time, a, b, allowA, allowB});
    }
    static int Period(bool panel, bool pet)
    {
        return (int)Tray.GetMethod("QuotaInterval", Flags).Invoke(null, new object[]{panel,pet});
    }
    static void VerifyCycle(bool panel, bool pet, int period)
    {
        Check(Period(panel, pet) == period, "interval " + period);
        object a = Create(), b = Create();
        int count = 0;
        for (long ms=0; ms<period*4; ms+=1000)
        {
            int chosen = Pick(ms,a,b);
            int want = ms%period==0 ? 1 : ms%period==30000 ? 2 : 0;
            if (chosen != want) throw new Exception("stagger at " + ms + " got " + chosen);
            if (chosen==0) continue;
            Run(chosen==1 ? a:b, "Started", ms,period);
            count++;
        }
        Check(count==8, "four complete staggered cycles " + period);
    }
    static void VerifyFailures(int interval)
    {
        object a=Create(), b=Create();
        Run(a,"Observe",false);
        long now=0;
        foreach (int floor in new[]{60000,120000,240000,480000,480000})
        {
            Run(b,"Started",now,interval);
            Run(b,"Finished",false);
            long due=now+Math.Max(interval,floor);
            Check(Pick(due-1,a,b)==0 && Pick(due,a,b)==2,"no early retry, period " + interval + " floor " + floor);
            Run(b,"Reschedule",now+33000,60000,true);
            Check(Pick(now+floor-1,a,b)==0 && Pick(now+floor,a,b)==2,"open respects failure floor " + floor);
            Run(b,"Reschedule",now+35000,interval,false);
            Check(Pick(due-1,a,b)==0 && Pick(due,a,b)==2,"close respects background floor");
            now=due;
        }
        Run(b,"Started",now,interval);
        Run(b,"Finished",true);
        Check(Pick(now+interval-1,a,b)==0 && Pick(now+interval,a,b)==2,"recovery restores cadence");
        Run(b,"Started",now+interval,60000);
        Run(b,"Finished",false);
        Check(Pick(now+interval+60000,a,b)==2,"recovery resets failure count");
        Run(b,"Observe",false);
        Run(b,"Observe",true);
        Check(Pick(now+interval+20000,a,b)==2,"provider restart resets backoff");
    }
    public static void Main()
    {
        VerifyCycle(false,true,180000);
        VerifyCycle(false,false,300000);
        VerifyCycle(true,true,60000);
        VerifyCycle(true,false,60000);
        VerifyFailures(60000);
        VerifyFailures(180000);
        VerifyFailures(300000);
        object a=Create(), b=Create();
        Check(Pick(0,a,b,false,true)==2 && Pick(0,a,b,false,false)==0,"provider action guard");
        Run(a,"Started",0L,180000);
        using (var token=new CancellationTokenSource())
        {
            Poll.GetField("Request", Flags).SetValue(a,token);
            Check(Pick(45000,a,b)==0,"slow command blocks next CLI even after offset");
            Run(a,"Observe",false);
            Check(token.IsCancellationRequested && Pick(46000,a,b)==0,"wait for cancelled process");
            Poll.GetField("Request", Flags).SetValue(a,null);
            Check(Pick(47000,a,b)==2,"single provider resumes");
        }
        Run(b,"Started",47000L,180000);
        Run(b,"Finished",false);
        Check(Pick(82000,a,b)==0,"no 15-second retry on timeout");
        Run(a,"Observe",true);
        Check(Pick(76000,a,b)==0 && Pick(77000,a,b)==1,"other provider can run during backoff");
        Run(a,"Started",93000L,180000);
        Run(a,"Reschedule",190000L,60000,true);
        Run(b,"Reschedule",190000L,60000,true);
        Check(Pick(190000,a,b)==2,"open refresh picks older provider first");
        Run(b,"Started",190000L,60000);
        Check(Pick(191000,a,b)==0 && Pick(220000,a,b)==1,"open refresh stays staggered");
        Run(a,"Started",220000L,60000);
        Run(a,"Reschedule",221000L,180000,false);
        Run(b,"Reschedule",221000L,180000,false);
        Check(Pick(369000,a,b)==0 && Pick(370000,a,b)==2,"closing restores background schedule");
    }
}
